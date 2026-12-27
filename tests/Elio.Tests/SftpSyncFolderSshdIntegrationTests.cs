using Elio.Connections;
using Elio.Sync;
using Elio.UI;

namespace Elio.Tests;

/// <summary>Sync through a folder on a real OpenSSH server, by two devices at once. Opt-in like <see cref="SshdIntegrationTests"/>.</summary>
public sealed class SftpSyncFolderSshdIntegrationTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private static Task<SftpConnection> ConnectAsync(CancellationToken cancellation) =>
        SftpConnection.ConnectAsync([SshdTarget.FromEnvironment()!.Endpoint()], static (_, _) => true, cancellation);

    private static VaultUpload Upload(long expected, string data) => new() { ExpectedVersion = expected, Keyring = "{}", Data = data };

    [SshdFact]
    public async Task TwoDevices_SeeEachOther_AndNeverOverwrite()
    {
        string path = $"sync-{Guid.NewGuid():N}/inner";
        SftpSyncFolder first = new(path, ConnectAsync), second = new("~/" + path, ConnectAsync);
        FolderSyncStore one = new(first), two = new(second);
        try
        {
            Assert.Null(await one.GetAsync(CancellationToken.None).WaitAsync(Patience));
            Assert.Equal(1, await one.PutAsync(Upload(0, "a"), CancellationToken.None).WaitAsync(Patience));
            Assert.Equal((1, "a"), await ReadAsync(two));

            // The other device wrote meanwhile, so what this one read is old.
            Assert.Equal(2, await two.PutAsync(Upload(1, "b"), CancellationToken.None).WaitAsync(Patience));
            await Assert.ThrowsAsync<SyncConflictException>(() => one.PutAsync(Upload(1, "c"), CancellationToken.None).WaitAsync(Patience));
            Assert.Equal((2, "b"), await ReadAsync(one));

            // Let go of, the connection is made again by itself.
            await first.CloseAsync();
            Assert.Equal((2, "b"), await ReadAsync(one));
            Assert.Single(await first.ListAsync(CancellationToken.None));

            using SftpConnection look = await ConnectAsync(CancellationToken.None);
            string folder = SftpSyncFolder.FullPath(path, look.HomeDirectory);
            Assert.EndsWith("rwx------", (await look.ListAsync(RemotePath.Parent(folder), CancellationToken.None)).Single().Permissions);
        }
        finally
        {
            await one.DeleteAsync(CancellationToken.None);
            await first.CloseAsync();
            await second.CloseAsync();
        }

        static async Task<(long, string)> ReadAsync(FolderSyncStore store)
        {
            StoredVault stored = (await store.GetAsync(CancellationToken.None).WaitAsync(Patience))!;
            return (stored.Version, stored.Data);
        }
    }
}
