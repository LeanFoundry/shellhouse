using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Elio.Core;

namespace Elio.Sync;

internal sealed class GoogleFile
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

internal sealed class GoogleFileList
{
    public string? NextPageToken { get; set; }
    public List<GoogleFile> Files { get; set; } = [];
}

internal sealed class GoogleNewFile
{
    public string Name { get; set; } = string.Empty;
    public string[] Parents { get; set; } = [];
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(GoogleFileList))]
[JsonSerializable(typeof(GoogleFile))]
[JsonSerializable(typeof(GoogleNewFile))]
internal sealed partial class GoogleFileJson : JsonSerializerContext;

/// <summary>The hidden folder Google Drive keeps for this app in the user's own drive.</summary>
/// <param name="access">Gives a token for the next request.</param>
public sealed class GoogleDriveFolder(HttpClient http, Func<CancellationToken, Task<string>> access) : ISyncFolder
{
    private const string Files = "https://www.googleapis.com/drive/v3/files";
    private const string Uploads = "https://www.googleapis.com/upload/drive/v3/files";
    private const string Folder = "appDataFolder";

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string address, HttpContent? content, CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(method, address) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await access(cancellation).ConfigureAwait(false));
        return await http.SendAsync(request, cancellation).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SyncFolderFile>> ListAsync(CancellationToken cancellation)
    {
        var files = new List<SyncFolderFile>();
        string? page = null;
        do
        {
            string address = $"{Files}?spaces={Folder}&pageSize=100&fields=nextPageToken,files(id,name)" + (page is null ? string.Empty : "&pageToken=" + Uri.EscapeDataString(page));
            using HttpResponseMessage response = await SendAsync(HttpMethod.Get, address, null, cancellation).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            GoogleFileList list = await response.Content.ReadFromJsonAsync(GoogleFileJson.Default.GoogleFileList, cancellation).ConfigureAwait(false) ?? new GoogleFileList();
            files.AddRange(list.Files.Select(f => new SyncFolderFile(f.Id, f.Name)));
            page = list.NextPageToken;
        }
        while (page is not null);

        return files;
    }

    public async Task<byte[]?> ReadAsync(SyncFolderFile file, CancellationToken cancellation)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, $"{Files}/{Uri.EscapeDataString(file.Id)}?alt=media", null, cancellation).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false);
    }

    public async Task<SyncFolderFile> CreateAsync(string name, byte[] content, CancellationToken cancellation)
    {
        // One request with the name and the content, so that the file is never there without what belongs in it.
        using var both = new MultipartContent("related");
        both.Add(Json(JsonSerializer.SerializeToUtf8Bytes(new GoogleNewFile { Name = name, Parents = [Folder] }, GoogleFileJson.Default.GoogleNewFile)));
        both.Add(Json(content));

        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, $"{Uploads}?uploadType=multipart&fields=id,name", both, cancellation).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        GoogleFile made = await response.Content.ReadFromJsonAsync(GoogleFileJson.Default.GoogleFile, cancellation).ConfigureAwait(false)
            ?? throw new IOException(L.T("Google gave an answer this app does not understand."));
        return new SyncFolderFile(made.Id, made.Name);
    }

    public async Task DeleteAsync(SyncFolderFile file, CancellationToken cancellation)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Delete, $"{Files}/{Uri.EscapeDataString(file.Id)}", null, cancellation).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.NotFound) response.EnsureSuccessStatusCode();
    }

    private static ByteArrayContent Json(byte[] content) => new(content) { Headers = { ContentType = new MediaTypeHeaderValue("application/json") } };
}
