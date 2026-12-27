using Elio.Connections;
using Elio.Sync;
using Renci.SshNet.Common;

namespace Elio.UI;

/// <summary>A folder on one of the user's own servers that sync keeps its data in, reached by SFTP.</summary>
/// <param name="path">The folder. A path that does not start with a slash is below the home folder.</param>
/// <param name="connect">Logs in to the server. Called again when a connection was lost.</param>
internal sealed class SftpSyncFolder(string path, Func<CancellationToken, Task<SftpConnection>> connect) : ISyncFolder
{
    // Encrypted libraries are small. The server's own limit is 4 MB.
    private const int LargestFile = 32 * 1024 * 1024;

    // Only the owner needs to see it, though what is in there is encrypted.
    private const int OwnerOnly = 0b111_000_000;

    // Sync and the sync window may both be at it, over the one connection.
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private SftpConnection? _connection;
    private string _folder = string.Empty;

    /// <summary>The folder as the server knows it, however the user wrote it.</summary>
    internal static string FullPath(string given, string home)
    {
        string trimmed = given.Trim();
        if (trimmed == "~" || trimmed.StartsWith("~/", StringComparison.Ordinal)) trimmed = trimmed[1..].TrimStart('/');
        if (!trimmed.StartsWith('/')) trimmed = RemotePath.Combine(home, trimmed);
        return trimmed.Length > 1 ? trimmed.TrimEnd('/') : trimmed;
    }

    private async Task<T> WithServerAsync<T>(Func<SftpConnection, Task<T>> work, CancellationToken cancellation)
    {
        await _oneAtATime.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            if (_connection is not { IsConnected: true })
            {
                _connection?.Dispose();
                _connection = null;
                SftpConnection opened = await connect(cancellation).ConfigureAwait(false);
                _connection = opened;
                _folder = FullPath(path, opened.HomeDirectory);
                await MakeFolderAsync(opened, _folder, cancellation).ConfigureAwait(false);
            }

            return await work(_connection).ConfigureAwait(false);
        }
        catch (SshException ex)
        {
            throw new IOException(ex.Message, ex);
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    private static async Task MakeFolderAsync(SftpConnection server, string folder, CancellationToken cancellation)
    {
        if (await server.StatAsync(folder, cancellation).ConfigureAwait(false) is not null) return;

        string parent = RemotePath.Parent(folder);
        if (parent != folder) await MakeFolderAsync(server, parent, cancellation).ConfigureAwait(false);
        await server.CreateDirectoryAsync(folder, cancellation).ConfigureAwait(false);
        await server.ChangeModeAsync(new RemoteEntry(RemotePath.NameOf(folder), folder, 0, default, IsDirectory: true, IsSymbolicLink: false, string.Empty), OwnerOnly, cancellation).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<SyncFolderFile>> ListAsync(CancellationToken cancellation) => WithServerAsync<IReadOnlyList<SyncFolderFile>>(
        async server => (await server.ListAsync(_folder, cancellation).ConfigureAwait(false)).Where(e => !e.IsDirectory).Select(e => new SyncFolderFile(e.FullPath, e.Name)).ToList(),
        cancellation);

    public Task<byte[]?> ReadAsync(SyncFolderFile file, CancellationToken cancellation) => WithServerAsync<byte[]?>(
        async server =>
        {
            try
            {
                return await server.ReadAsync(file.Id, LargestFile, cancellation).ConfigureAwait(false);
            }
            catch (SftpPathNotFoundException)
            {
                return null;
            }
        },
        cancellation);

    // Written under another name first and then renamed, so that no listing shows it before all of it is there.
    public Task<SyncFolderFile> CreateAsync(string name, byte[] content, CancellationToken cancellation) => WithServerAsync(
        async server =>
        {
            string full = RemotePath.Combine(_folder, name);
            await server.WriteAsync(full, content, cancellation).ConfigureAwait(false);
            return new SyncFolderFile(full, name);
        },
        cancellation);

    public Task DeleteAsync(SyncFolderFile file, CancellationToken cancellation) => WithServerAsync(
        async server =>
        {
            try
            {
                await server.DeleteFileAsync(file.Id, cancellation).ConfigureAwait(false);
            }
            catch (SftpPathNotFoundException)
            {
                // Another device removed it first.
            }

            return true;
        },
        cancellation);

    /// <summary>Lets go of the connection until the folder is needed again.</summary>
    public async Task CloseAsync()
    {
        await _oneAtATime.WaitAsync().ConfigureAwait(false);
        _connection?.Dispose();
        _connection = null;
        _oneAtATime.Release();
    }
}
