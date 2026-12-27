using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Elio.Core;

namespace Elio.Sync;

/// <summary>Google no longer takes the sign-in kept on this device: it was withdrawn, or not used for months.</summary>
public sealed class GoogleSignedOutException() : IOException(L.T("Google asks you to sign in again. Open Sync and connect Google Drive once more."));

/// <summary>What Google knows this app by. A desktop app cannot keep the second half secret, and Google does not take it for one.</summary>
public sealed record GoogleClient(string Id, string? Secret)
{
    /// <summary>
    /// The one this build was made with, or the one in the environment. Null in a build that was given none, which then
    /// does not offer Google Drive.
    /// </summary>
    public static GoogleClient? Current { get; } =
        Of(Environment.GetEnvironmentVariable("SHELLHOUSE_GOOGLE_CLIENT_ID"), Environment.GetEnvironmentVariable("SHELLHOUSE_GOOGLE_CLIENT_SECRET"))
        ?? Of(BuiltIn("GoogleClientId"), BuiltIn("GoogleClientSecret"));

    private static GoogleClient? Of(string? id, string? secret) =>
        string.IsNullOrWhiteSpace(id) ? null : new GoogleClient(id.Trim(), string.IsNullOrWhiteSpace(secret) ? null : secret.Trim());

    private static string? BuiltIn(string key) =>
        typeof(GoogleClient).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value;
}

internal sealed class GoogleTokens
{
    [JsonPropertyName("access_token")]
    public string? AccessToken { get; set; }

    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; set; }

    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }
}

[JsonSerializable(typeof(GoogleTokens))]
internal sealed partial class GoogleJson : JsonSerializerContext;

/// <summary>
/// Signs in to Google in the browser and keeps what it takes to go on without asking again. Only the app's own hidden
/// folder in the user's drive is asked for: none of their other files can be seen with it.
/// </summary>
public sealed class GoogleSignIn(GoogleClient client, HttpClient http)
{
    public const string Scope = "https://www.googleapis.com/auth/drive.appdata";

    private static readonly Uri TokenAddress = new("https://oauth2.googleapis.com/token");
    private static readonly Uri RevokeAddress = new("https://oauth2.googleapis.com/revoke");
    private static readonly TimeSpan Margin = TimeSpan.FromMinutes(1);

    // A browser may open connections it sends nothing on, so one that stays silent is given up soon.
    private static readonly TimeSpan RequestPatience = TimeSpan.FromSeconds(10);
    private const int LargestRequest = 16 * 1024;

    private (string Token, DateTime Until, string For)? _access;

    /// <summary>Opens Google's page in the browser and waits for the user to come back from it. Returns the refresh token.</summary>
    /// <param name="open">Opens an address in the user's browser.</param>
    public async Task<string> SignInAsync(Func<Uri, Task> open, CancellationToken cancellation)
    {
        string verifier = Text(RandomNumberGenerator.GetBytes(32)), state = Text(RandomNumberGenerator.GetBytes(16));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string back = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";

        await open(new Uri("https://accounts.google.com/o/oauth2/v2/auth?" + Form(
            ("client_id", client.Id), ("redirect_uri", back), ("response_type", "code"), ("scope", Scope), ("state", state),
            ("code_challenge", Text(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))), ("code_challenge_method", "S256"),
            ("access_type", "offline"), ("prompt", "consent")))).ConfigureAwait(false);

        string code = await WaitForCodeAsync(listener, state, cancellation).ConfigureAwait(false);
        GoogleTokens tokens = await AskAsync(cancellation, ("grant_type", "authorization_code"), ("code", code), ("redirect_uri", back), ("code_verifier", verifier)).ConfigureAwait(false);
        string refresh = tokens.RefreshToken ?? throw new IOException(L.T("Google did not allow this app to stay signed in."));
        Keep(tokens, refresh);
        return refresh;
    }

    /// <summary>A token for the next requests, asked for again only when the last one runs out.</summary>
    public async Task<string> AccessAsync(string refreshToken, CancellationToken cancellation)
    {
        if (_access is { } known && known.For == refreshToken && known.Until > DateTime.UtcNow) return known.Token;
        return Keep(await AskAsync(cancellation, ("grant_type", "refresh_token"), ("refresh_token", refreshToken)).ConfigureAwait(false), refreshToken);
    }

    /// <summary>Tells Google that this app is done with the user's drive. What is stored there stays.</summary>
    public async Task RevokeAsync(string refreshToken, CancellationToken cancellation)
    {
        _access = null;
        using var content = new StringContent(Form(("token", refreshToken)), Encoding.UTF8, "application/x-www-form-urlencoded");
        using HttpResponseMessage response = await http.PostAsync(RevokeAddress, content, cancellation).ConfigureAwait(false);
    }

    private string Keep(GoogleTokens tokens, string refreshToken)
    {
        string token = tokens.AccessToken ?? throw new IOException(L.T("Google gave an answer Elio does not understand."));
        _access = (token, DateTime.UtcNow + TimeSpan.FromSeconds(tokens.ExpiresIn) - Margin, refreshToken);
        return token;
    }

    private async Task<GoogleTokens> AskAsync(CancellationToken cancellation, params (string, string)[] fields)
    {
        (string, string)[] all = [.. fields, ("client_id", client.Id), .. client.Secret is { } secret ? new[] { ("client_secret", secret) } : []];
        using var content = new StringContent(Form(all), Encoding.UTF8, "application/x-www-form-urlencoded");
        using HttpResponseMessage response = await http.PostAsync(TokenAddress, content, cancellation).ConfigureAwait(false);

        GoogleTokens? tokens = null;
        try
        {
            tokens = await response.Content.ReadFromJsonAsync(GoogleJson.Default.GoogleTokens, cancellation).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            // A page of some proxy in between. The status below says enough.
        }

        if (tokens?.Error == "invalid_grant") throw new GoogleSignedOutException();
        response.EnsureSuccessStatusCode();
        return tokens ?? throw new IOException(L.T("Google gave an answer Elio does not understand."));
    }

    // Google sends the browser back to a port on this computer. Whatever else knocks there is turned away.
    private static async Task<string> WaitForCodeAsync(TcpListener listener, string state, CancellationToken cancellation)
    {
        while (true)
        {
            using TcpClient browser = await listener.AcceptTcpClientAsync(cancellation).ConfigureAwait(false);
            NetworkStream stream = browser.GetStream();
            Dictionary<string, string>? query = null;
            try
            {
                using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                patience.CancelAfter(RequestPatience);
                query = QueryOf(await FirstLineAsync(stream, patience.Token).ConfigureAwait(false));
                bool ours = query is not null && query.GetValueOrDefault("state") == state;
                string said = !ours ? "Not found" : query!.ContainsKey("code") ? L.T("Done. You can close this page and go back to the app.") : L.T("Google Drive was not connected. You can close this page.");
                await AnswerAsync(stream, ours, said, patience.Token).ConfigureAwait(false);
                if (!ours) continue;
            }
            catch (Exception ex) when (ex is IOException || (ex is OperationCanceledException && !cancellation.IsCancellationRequested))
            {
                // The answer to the browser may fail after the code has arrived, and the code is what counts.
                if (query is null || query.GetValueOrDefault("state") != state) continue;
            }

            return query!.GetValueOrDefault("code") ?? throw new OperationCanceledException(L.T("Google Drive was not connected."));
        }
    }

    private static async Task<string> FirstLineAsync(NetworkStream stream, CancellationToken cancellation)
    {
        var read = new MemoryStream();
        byte[] buffer = new byte[2048];
        while (read.Length < LargestRequest)
        {
            int count = await stream.ReadAsync(buffer, cancellation).ConfigureAwait(false);
            if (count == 0) break;
            read.Write(buffer, 0, count);
            if (Encoding.ASCII.GetString(read.ToArray()).Contains("\r\n\r\n", StringComparison.Ordinal)) break;
        }

        return Encoding.ASCII.GetString(read.ToArray()).Split("\r\n")[0];
    }

    // "GET /?state=...&code=... HTTP/1.1"
    private static Dictionary<string, string>? QueryOf(string line)
    {
        string[] parts = line.Split(' ');
        if (parts.Length != 3 || parts[0] != "GET" || !parts[1].StartsWith("/?", StringComparison.Ordinal)) return null;

        var query = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string pair in parts[1][2..].Split('&'))
        {
            int equals = pair.IndexOf('=');
            if (equals > 0) query[Uri.UnescapeDataString(pair[..equals])] = Uri.UnescapeDataString(pair[(equals + 1)..].Replace('+', ' '));
        }

        return query;
    }

    private static async Task AnswerAsync(NetworkStream stream, bool found, string text, CancellationToken cancellation)
    {
        byte[] body = Encoding.UTF8.GetBytes($"<!doctype html><meta charset=utf-8><title>{WebUtility.HtmlEncode(text)}</title><p style=\"font:18px sans-serif;margin:3em\">{WebUtility.HtmlEncode(text)}</p>");
        string head = $"HTTP/1.1 {(found ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), cancellation).ConfigureAwait(false);
        await stream.WriteAsync(body, cancellation).ConfigureAwait(false);
    }

    private static string Form(params (string Name, string Value)[] fields) =>
        string.Join('&', fields.Select(f => $"{Uri.EscapeDataString(f.Name)}={Uri.EscapeDataString(f.Value)}"));

    private static string Text(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
