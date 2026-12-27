using System.Net;
using System.Text;
using System.Text.Json;
using Elio.Sync;

namespace Elio.Tests;

/// <summary>Sync through Google Drive, against a stand-in that answers as Google's documentation says it does.</summary>
public sealed class GoogleDriveSyncTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private sealed class Google : HttpMessageHandler
    {
        private int _made;

        public Dictionary<string, (string Name, string Content)> Files { get; } = [];

        public List<(string Address, string Body)> Asked { get; } = [];

        public bool Withdrawn { get; set; }

        public int PageSize { get; set; } = 100;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string address = request.RequestUri!.ToString();
            string body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Asked.Add((address, body));

            if (address == "https://oauth2.googleapis.com/token")
                return Withdrawn ? Json("{\"error\":\"invalid_grant\"}", HttpStatusCode.BadRequest) : Json("{\"access_token\":\"access-1\",\"refresh_token\":\"refresh-1\",\"expires_in\":3600}");

            Assert.Equal("Bearer access-1", request.Headers.Authorization?.ToString());
            string id = request.RequestUri.Segments[^1];
            if (request.Method == HttpMethod.Post)
            {
                Assert.StartsWith("multipart/related", request.Content!.Headers.ContentType!.ToString(), StringComparison.Ordinal);
                string[] parts = body.Split("\r\n\r\n");
                using JsonDocument about = JsonDocument.Parse(parts[1].Split("\r\n")[0]);
                Assert.Equal("appDataFolder", about.RootElement.GetProperty("parents")[0].GetString());
                string made = $"id-{++_made}", name = about.RootElement.GetProperty("name").GetString()!;
                Files[made] = (name, parts[2].Split("\r\n")[0]);
                return Json($"{{\"id\":\"{made}\",\"name\":\"{name}\"}}");
            }

            if (request.Method == HttpMethod.Delete) return new HttpResponseMessage(Files.Remove(id) ? HttpStatusCode.NoContent : HttpStatusCode.NotFound);
            if (address.Contains("alt=media", StringComparison.Ordinal))
                return Files.TryGetValue(id, out var file) ? Json(file.Content) : new HttpResponseMessage(HttpStatusCode.NotFound);

            Assert.Contains("spaces=appDataFolder", address, StringComparison.Ordinal);
            int from = address.Contains("pageToken=", StringComparison.Ordinal) ? int.Parse(address.Split("pageToken=")[1]) : 0;
            string files = string.Join(',', Files.Skip(from).Take(PageSize).Select(f => $"{{\"id\":\"{f.Key}\",\"name\":\"{f.Value.Name}\"}}"));
            string next = from + PageSize < Files.Count ? $"\"nextPageToken\":\"{from + PageSize}\"," : string.Empty;
            return Json($"{{{next}\"files\":[{files}]}}");
        }

        private static HttpResponseMessage Json(string text, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
    }

    private static GoogleSignIn SignIn(HttpClient http) => new(new GoogleClient("client-1", "half-secret"), http);

    [Fact]
    public async Task Drive_StoresVersionsInTheAppsOwnFolder_AcrossPagesOfTheListing()
    {
        var google = new Google { PageSize = 1 };
        using var http = new HttpClient(google);
        GoogleSignIn signIn = SignIn(http);
        google.Files["other"] = ("something-else.txt", "x");
        var store = new FolderSyncStore(new GoogleDriveFolder(http, token => signIn.AccessAsync("refresh-1", token)));

        Assert.Null(await store.GetAsync(CancellationToken.None));
        await store.PutAsync(new VaultUpload { Keyring = "{}", Data = "one" }, CancellationToken.None);
        await store.PutAsync(new VaultUpload { ExpectedVersion = 1, Keyring = "{}", Data = "two" }, CancellationToken.None);

        Assert.Equal("two", (await store.GetAsync(CancellationToken.None))!.Data);
        Assert.Equal(2, google.Files.Count);
        Assert.Single(google.Asked, a => a.Address.EndsWith("/token", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SignIn_TakesOnlyTheAnswerToItsOwnQuestion_AndProvesThatItAsked()
    {
        var google = new Google();
        using var http = new HttpClient(google);
        using var browser = new HttpClient();
        string challenge = string.Empty;

        string refresh = await SignIn(http).SignInAsync(async page =>
        {
            Dictionary<string, string> asked = page.Query[1..].Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
            Assert.Equal("accounts.google.com", page.Host);
            Assert.Equal((GoogleSignIn.Scope, "S256", "offline"), (asked["scope"], asked["code_challenge_method"], asked["access_type"]));
            Assert.StartsWith("http://127.0.0.1:", asked["redirect_uri"], StringComparison.Ordinal);
            challenge = asked["code_challenge"];

            _ = Task.Run(async () =>
            {
                Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(asked["redirect_uri"] + "/favicon.ico")).StatusCode);
                Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(asked["redirect_uri"] + "/?state=forged&code=planted")).StatusCode);
                await browser.GetAsync($"{asked["redirect_uri"]}/?state={asked["state"]}&code=4%2Fgood");
            });
            await Task.CompletedTask;
        }, CancellationToken.None).WaitAsync(Patience);

        Assert.Equal("refresh-1", refresh);
        string body = Assert.Single(google.Asked).Body;
        Assert.Contains("code=4%2Fgood", body, StringComparison.Ordinal);
        Assert.Contains("client_secret=half-secret", body, StringComparison.Ordinal);
        string verifier = body.Split('&').Single(p => p.StartsWith("code_verifier=", StringComparison.Ordinal))["code_verifier=".Length..];
        Assert.Equal(challenge, Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_'));
    }

    [Fact]
    public async Task SignIn_RefusedByTheUser_IsACancellation()
    {
        using var http = new HttpClient(new Google());
        using var browser = new HttpClient();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SignIn(http).SignInAsync(page =>
        {
            Dictionary<string, string> asked = page.Query[1..].Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
            _ = browser.GetAsync($"{asked["redirect_uri"]}/?state={asked["state"]}&error=access_denied");
            return Task.CompletedTask;
        }, CancellationToken.None).WaitAsync(Patience));
    }

    [Fact]
    public async Task Access_AfterTheUserWithdrewIt_AsksToSignInAgain()
    {
        using var http = new HttpClient(new Google { Withdrawn = true });

        await Assert.ThrowsAsync<GoogleSignedOutException>(() => SignIn(http).AccessAsync("refresh-1", CancellationToken.None));
    }
}
