using System.Text;
using Elio.Core;
using Elio.Sync;

namespace Elio.Tests;

/// <summary>Sync through a plain folder, where nothing but the devices themselves watches over the versions.</summary>
public sealed class FolderSyncStoreTests
{
    private const string Passphrase = "correct horse battery staple";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private static readonly Func<TimeSpan, CancellationToken, Task> NoWait = (_, _) => Task.CompletedTask;

    /// <summary>A folder in memory that can be made to do something between two steps of a device.</summary>
    private sealed class MemoryFolder : ISyncFolder
    {
        private readonly Lock _lock = new();
        private readonly Dictionary<string, byte[]> _files = [];

        public Action? AfterNextCreate { get; set; }

        public Action? AfterNextList { get; set; }

        public string[] Names
        {
            get { lock (_lock) return [.. _files.Keys.Order(StringComparer.Ordinal)]; }
        }

        public void Put(string name, string content)
        {
            lock (_lock) _files[name] = Encoding.UTF8.GetBytes(content);
        }

        public void Remove(string name)
        {
            lock (_lock) _files.Remove(name);
        }

        public async Task<IReadOnlyList<SyncFolderFile>> ListAsync(CancellationToken cancellation)
        {
            await Task.Yield();
            List<SyncFolderFile> files = Names.Select(n => new SyncFolderFile(n, n)).ToList();
            Action? after = AfterNextList;
            AfterNextList = null;
            after?.Invoke();
            return files;
        }

        public async Task<byte[]?> ReadAsync(SyncFolderFile file, CancellationToken cancellation)
        {
            await Task.Yield();
            lock (_lock) return _files.GetValueOrDefault(file.Id);
        }

        public async Task<SyncFolderFile> CreateAsync(string name, byte[] content, CancellationToken cancellation)
        {
            await Task.Yield();
            lock (_lock) _files.Add(name, content);
            Action? after = AfterNextCreate;
            AfterNextCreate = null;
            after?.Invoke();
            return new SyncFolderFile(name, name);
        }

        public async Task DeleteAsync(SyncFolderFile file, CancellationToken cancellation)
        {
            await Task.Yield();
            Remove(file.Id);
        }
    }

    private static VaultUpload Upload(long expected, string data) => new() { ExpectedVersion = expected, Keyring = "{}", Data = data };

    [Fact]
    public async Task Put_KeepsOnlyTheNewestVersion_AndAStaleOneIsAConflict()
    {
        var folder = new MemoryFolder();
        var store = new FolderSyncStore(folder, NoWait);

        Assert.Null(await store.GetAsync(CancellationToken.None));
        Assert.Equal(1, await store.PutAsync(Upload(0, "first"), CancellationToken.None));
        Assert.Equal(2, await store.PutAsync(Upload(1, "second"), CancellationToken.None));

        await Assert.ThrowsAsync<SyncConflictException>(() => store.PutAsync(Upload(1, "stale"), CancellationToken.None));
        await Assert.ThrowsAsync<SyncConflictException>(() => store.PutAsync(Upload(0, "fresh start"), CancellationToken.None));

        StoredVault stored = (await store.GetAsync(CancellationToken.None))!;
        Assert.Equal((2, "second"), (stored.Version, stored.Data));
        Assert.Single(folder.Names);
    }

    [Fact]
    public async Task Put_WhenAnotherDeviceWroteTheSameVersion_TakesItsOwnBackAndKeepsTheOldOne()
    {
        var folder = new MemoryFolder();
        var store = new FolderSyncStore(folder, NoWait);
        await store.PutAsync(Upload(0, "first"), CancellationToken.None);
        string first = Assert.Single(folder.Names);

        folder.AfterNextCreate = () => folder.Put("vault-0000000002-00ff.json", "{\"version\":2,\"keyring\":\"{}\",\"data\":\"theirs\"}");
        await Assert.ThrowsAsync<SyncConflictException>(() => store.PutAsync(Upload(1, "mine"), CancellationToken.None));

        Assert.Equal([first, "vault-0000000002-00ff.json"], folder.Names);
        Assert.Equal("theirs", (await store.GetAsync(CancellationToken.None))!.Data);
    }

    [Fact]
    public async Task Get_WaitsWhileTwoFilesHaveTheSameVersion_AndTakesTheSameOneEverywhereIfBothStay()
    {
        var folder = new MemoryFolder();
        folder.Put("vault-0000000002-aa.json", "{\"keyring\":\"{}\",\"data\":\"one\"}");
        folder.Put("vault-0000000002-bb.json", "{\"keyring\":\"{}\",\"data\":\"other\"}");
        int waits = 0;

        var settled = new FolderSyncStore(folder, (_, _) =>
        {
            if (++waits == 2) folder.Remove("vault-0000000002-aa.json");
            return Task.CompletedTask;
        });
        Assert.Equal("other", (await settled.GetAsync(CancellationToken.None))!.Data);

        folder.Put("vault-0000000002-aa.json", "{\"keyring\":\"{}\",\"data\":\"one\"}");
        Assert.Equal("one", (await new FolderSyncStore(folder, NoWait).GetAsync(CancellationToken.None))!.Data);
    }

    [Fact]
    public async Task Get_WhenTheFileGoesBetweenListingAndReading_LooksAgain()
    {
        var folder = new MemoryFolder();
        folder.Put("vault-0000000001-aa.json", "{\"keyring\":\"{}\",\"data\":\"old\"}");
        folder.AfterNextList = () =>
        {
            folder.Remove("vault-0000000001-aa.json");
            folder.Put("vault-0000000002-bb.json", "{\"keyring\":\"{}\",\"data\":\"new\"}");
        };

        Assert.Equal("new", (await new FolderSyncStore(folder, NoWait).GetAsync(CancellationToken.None))!.Data);
    }

    [Fact]
    public async Task OtherFilesInTheFolder_AreNeitherReadNorRemoved()
    {
        var folder = new MemoryFolder();
        string[] others = ["holiday.jpg", "vault-.json", "vault-0000000009-zz.json", "vault-0000000009-aa.json.part", "vault-7.json"];
        foreach (string name in others) folder.Put(name, "x");
        var store = new FolderSyncStore(folder, NoWait);

        await store.PutAsync(Upload(0, "first"), CancellationToken.None);
        await store.DeleteAsync(CancellationToken.None);

        Assert.Equal(others.Order(StringComparer.Ordinal), folder.Names);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("null")]
    public async Task Get_OfAFileThatIsNotOurs_SaysItIsDamaged(string content)
    {
        var folder = new MemoryFolder();
        folder.Put("vault-0000000001-aa.json", content);

        await Assert.ThrowsAsync<InvalidDataException>(() => new FolderSyncStore(folder, NoWait).GetAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ManyDevicesWritingAtOnce_NeverBothBelieveTheyWroteTheSameVersion()
    {
        var folder = new MemoryFolder();
        var won = new System.Collections.Concurrent.ConcurrentBag<long>();

        await Task.WhenAll(Enumerable.Range(0, 6).Select(device => Task.Run(async () =>
        {
            var store = new FolderSyncStore(folder, (_, token) => Task.Delay(Random.Shared.Next(1, 8), token));
            for (int i = 0; i < 40; i++)
            {
                long version = (await store.GetAsync(CancellationToken.None))?.Version ?? 0;
                try
                {
                    won.Add(await store.PutAsync(Upload(version, $"{device}-{i}"), CancellationToken.None));
                }
                catch (SyncConflictException)
                {
                    // Expected of all but one.
                }
            }
        }))).WaitAsync(Patience);

        Assert.NotEmpty(won);
        Assert.Equal(won.Count, won.Distinct().Count());
        Assert.Single(folder.Names);
    }

    private sealed class Device : ISyncLocal
    {
        private byte[]? _key;

        public SyncDocument State { get; private set; } = new();

        public SyncDocument Capture() => State.Clone();

        public void Apply(SyncDocument merged) => State = merged.Clone();

        public byte[]? LoadDataKey() => _key;

        public void SaveDataKey(byte[]? key) => _key = key;
    }

    [Fact]
    public async Task TwoDevices_ShareEditsMadeAtTheSameTime_AndTheFolderHoldsOnlyCiphertext()
    {
        var folder = new MemoryFolder();
        Device laptop = new(), desktop = new();
        SyncEngine onLaptop = new(new FolderSyncStore(folder, NoWait), laptop), onDesktop = new(new FolderSyncStore(folder, NoWait), desktop);

        laptop.State.Hosts.Add(new HostEntry { Name = "private-web", Address = "web.example.invalid", ModifiedUtc = DateTime.UtcNow });
        await onLaptop.CreateAsync(Passphrase, CancellationToken.None).WaitAsync(Patience);
        await onDesktop.UnlockAsync(Passphrase, CancellationToken.None).WaitAsync(Patience);
        await onDesktop.SyncAsync(CancellationToken.None).WaitAsync(Patience);

        laptop.State.Hosts.Add(new HostEntry { Name = "from-laptop", Address = "a.example.invalid", ModifiedUtc = DateTime.UtcNow });
        desktop.State.Hosts.Add(new HostEntry { Name = "from-desktop", Address = "b.example.invalid", ModifiedUtc = DateTime.UtcNow });
        await onLaptop.SyncAsync(CancellationToken.None).WaitAsync(Patience);
        await onDesktop.SyncAsync(CancellationToken.None).WaitAsync(Patience);
        await onLaptop.SyncAsync(CancellationToken.None).WaitAsync(Patience);

        string[] expected = ["from-desktop", "from-laptop", "private-web"];
        Assert.Equal(expected, laptop.State.Hosts.Select(h => h.Name).Order(StringComparer.Ordinal));
        Assert.Equal(expected, desktop.State.Hosts.Select(h => h.Name).Order(StringComparer.Ordinal));

        string stored = Encoding.UTF8.GetString((await folder.ReadAsync(new SyncFolderFile(folder.Names[0], folder.Names[0]), CancellationToken.None))!);
        Assert.DoesNotContain("private-web", stored, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("sync", "/home/me", "/home/me/sync")]
    [InlineData("~/a/b/", "/home/me", "/home/me/a/b")]
    [InlineData("~", "/home/me", "/home/me")]
    [InlineData(" /srv/sync/ ", "/home/me", "/srv/sync")]
    [InlineData("/", "/home/me", "/")]
    public void SftpFolder_IsBelowTheHomeFolderUnlessItStartsWithASlash(string given, string home, string expected) =>
        Assert.Equal(expected, UI.SftpSyncFolder.FullPath(given, home));

    [Fact]
    public async Task Put_OnTopOfAVersionThatWasTakenBackSinceItWasRead_IsAConflict()
    {
        var folder = new MemoryFolder();
        var store = new FolderSyncStore(folder, NoWait);
        await store.PutAsync(Upload(0, "first"), CancellationToken.None);

        folder.Put("vault-0000000002-00ff.json", "{\"version\":2,\"keyring\":\"{}\",\"data\":\"taken back\"}");
        Assert.Equal("taken back", (await store.GetAsync(CancellationToken.None))!.Data);
        folder.Remove("vault-0000000002-00ff.json");
        folder.Put("vault-0000000002-11ee.json", "{\"version\":2,\"keyring\":\"{}\",\"data\":\"theirs\"}");

        await Assert.ThrowsAsync<SyncConflictException>(() => store.PutAsync(Upload(2, "mine"), CancellationToken.None));
        Assert.Equal("theirs", (await store.GetAsync(CancellationToken.None))!.Data);
    }

    [Fact]
    public async Task Create_WhenTheConnectionDropsAfterTheUpload_StillGivesTheRecoveryKey()
    {
        var folder = new MemoryFolder();
        folder.AfterNextCreate = () => folder.AfterNextList = () => throw new IOException("The connection dropped.");
        var device = new Device();

        string recovery = await new SyncEngine(new FolderSyncStore(folder, NoWait), device).CreateAsync(Passphrase, CancellationToken.None).WaitAsync(Patience);

        var other = new Device();
        await new SyncEngine(new FolderSyncStore(folder, NoWait), other).UnlockAsync(recovery, CancellationToken.None).WaitAsync(Patience);
        Assert.Equal(device.LoadDataKey(), other.LoadDataKey());
    }

    [Fact]
    public async Task Create_WhenTheUploadNeverArrived_FailsAndKeepsNoKey()
    {
        var folder = new MemoryFolder();
        folder.AfterNextList = () => folder.AfterNextList = () => throw new IOException("The connection dropped.");
        var device = new Device();

        await Assert.ThrowsAsync<IOException>(() => new SyncEngine(new FolderSyncStore(folder, NoWait), device).CreateAsync(Passphrase, CancellationToken.None).WaitAsync(Patience));

        Assert.Null(device.LoadDataKey());
        Assert.Empty(folder.Names);
    }

    [Fact]
    public async Task Create_WhenTwoDevicesStartAtOnceAndBothStepBack_TriesAgain()
    {
        var folder = new MemoryFolder();
        folder.AfterNextCreate = () =>
        {
            folder.Put("vault-0000000001-00ff.json", "{}");
            folder.AfterNextList = () => folder.Remove("vault-0000000001-00ff.json");
        };
        var device = new Device();

        await new SyncEngine(new FolderSyncStore(folder, NoWait), device).CreateAsync(Passphrase, CancellationToken.None).WaitAsync(Patience);

        Assert.NotNull(device.LoadDataKey());
        Assert.Single(folder.Names);
    }
}
