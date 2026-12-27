using System.Text.Json;
using Avalonia.Threading;
using Elio.Core;
using Elio.Sync;

namespace Elio.UI;

/// <summary>The server that keeps the synced data wants something from the user before it lets sync in.</summary>
public sealed class SyncLoginNeededException() : IOException(L.T("The server that keeps your synced data needs you to log in. Open Sync and choose Sync now."));

/// <summary>Keeps this device's library in step with the encrypted copy, in the place the user chose for it.</summary>
public sealed class SyncCoordinator
{
    private const string DataKeyName = "sync-key";
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(2);

    private readonly DispatcherTimer _settle = new() { Interval = Settle };
    private bool _applying;
    private bool _running;
    private bool _again;

    // Whether this run has already gone round once more to send this device's settings.
    private bool _sentSettings;

    public SyncCoordinator() => _settle.Tick += (_, _) =>
    {
        _settle.Stop();
        _ = SyncNowAsync();
    };

    /// <summary>The user's own sync server, where the copy is kept on one.</summary>
    public Uri? Server => AppServices.Settings is { SyncPlace: SyncPlace.Server, SyncServer: { Length: > 0 } text }
        && Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) && !IsUpstream(uri) ? uri : null;

    /// <summary>Whether an address is one of the servers of the app this one was made from. Nothing is sent there.</summary>
    public static bool IsUpstream(Uri server) =>
        server.IdnHost.TrimEnd('.') is var host && (host.Equals("elio.sh", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".elio.sh", StringComparison.OrdinalIgnoreCase));

    /// <summary>The place the copy is kept in, in words the user knows it by.</summary>
    public string PlaceName => AppServices.Settings.SyncPlace switch
    {
        SyncPlace.GoogleDrive => "Google Drive",
        SyncPlace.Sftp => $"{FolderHost?.Name}: {AppServices.Settings.SyncFolder}",
        _ => Server?.Host ?? string.Empty,
    };

    public bool HasKey => AppServices.Vault.GetLocal(DataKeyName) is not null;

    /// <summary>The key the synced data is locked with, for handing to a device being added. Null while sync is off or locked.</summary>
    public byte[]? DataKey => AppServices.Vault.GetLocal(DataKeyName) is { } text ? Convert.FromBase64String(text) : null;

    /// <summary>Takes the key from a device that already syncs, which is what unlocking with the password would have produced.</summary>
    public void SetDataKey(byte[] key) => AppServices.Vault.SetLocal(DataKeyName, Convert.ToBase64String(key));

    private const string AccountKeyName = "sync-account";

    /// <summary>
    /// The key that says which store on the sync server is this user's. It is made up on the first device and typed
    /// into the others, where it is called the sync code. Null while this device has none.
    /// </summary>
    public string? AccountKey => AppServices.Vault.GetLocal(AccountKeyName);

    public void SetAccountKey(string? key) => AppServices.Vault.SetLocal(AccountKeyName, key);

    /// <summary>A new key of the form the server takes: "esk_" and 256 random bits.</summary>
    public static string NewAccountKey() => "esk_" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

    /// <summary>Whether text is a sync code, however it was pasted.</summary>
    public static bool IsAccountKey(string? text) =>
        text is { Length: 68 } && text.StartsWith("esk_", StringComparison.Ordinal) && text.AsSpan(4).IndexOfAnyExcept("0123456789abcdef") < 0;

    /// <summary>On, unlocked, and with what it takes to reach the place the copy is kept in.</summary>
    public bool IsOn => HasKey && AppServices.Settings.SyncPlace switch
    {
        SyncPlace.GoogleDrive => GoogleToken is not null,
        SyncPlace.Sftp => AppServices.Settings.SyncHost is not null,
        _ => Server is not null && AccountKey is not null,
    };

    public DateTime? LastSync { get; private set; }

    public string Status { get; private set; } = string.Empty;

    public event Action? Changed;

    private void Report(string status)
    {
        Status = status;
        Dispatcher.UIThread.Post(() => Changed?.Invoke());
    }

    /// <summary>Starts listening for changes. Called once at startup.</summary>
    public void Start()
    {
        AppServices.LibraryChanged += Schedule;
        AppServices.WorkspacesChanged += Schedule;
        AppServices.Vault.Changed += Schedule;
        if (!IsOn) return;

        // A server is logged in to from a window, and there is none yet.
        if (AppServices.Settings.SyncPlace == SyncPlace.Sftp) Schedule();
        else _ = SyncNowAsync();
    }

    /// <summary>Coming back to the app is a good moment to pick up changes made elsewhere.</summary>
    public void OnActivated()
    {
        if (LastSync is not DateTime last || DateTime.Now - last > ActivationGap) Schedule();
    }

    private static readonly TimeSpan ActivationGap = TimeSpan.FromMinutes(1);

    /// <summary>Syncs a moment after the last of a burst of changes.</summary>
    public void Schedule()
    {
        if (_applying || !IsOn) return;
        _settle.Stop();
        _settle.Start();
    }

    /// <summary>
    /// The server that carries shared terminals: the one set for it, or the user's sync server. Null where there is
    /// neither. Sharing does not need sync to be on.
    /// </summary>
    public Uri? RelayServer =>
        AppServices.Settings.ShareServer is { Length: > 0 } own && Uri.TryCreate(own, UriKind.Absolute, out Uri? chosen) && chosen.Scheme is "https" or "http" && !IsUpstream(chosen) ? chosen
        : Server;

    private const string GoogleTokenName = "sync-google";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    /// <summary>Signs in to Google. Null in a build that was given nothing to do that with, and on a phone.</summary>
    public static GoogleSignIn? Google { get; } = GoogleClient.Current is { } client && !AppServices.MobileLayout ? new GoogleSignIn(client, Http) : null;

    /// <summary>What Google gave this device to stay signed in with.</summary>
    public string? GoogleToken => AppServices.Vault.GetLocal(GoogleTokenName);

    public void SetGoogleToken(string? token) => AppServices.Vault.SetLocal(GoogleTokenName, token);

    private HostEntry? FolderHost => AppServices.Library.Hosts.FirstOrDefault(h => h.Id == AppServices.Settings.SyncHost);

    // The folder on a server that was used last, and which one it is.
    private (Guid Host, string Path, SftpSyncFolder Folder)? _folder;

    // Whether a login to that server may ask the user something. Sync that runs by itself never does.
    private bool _mayAsk;

    /// <summary>Works on the copy in the place that is set.</summary>
    /// <exception cref="InvalidOperationException">The place cannot be used as it is set.</exception>
    public SyncEngine Engine() => new(Store(), new AppLocal(this));

    private ISyncStore Store()
    {
        AppSettings settings = AppServices.Settings;
        switch (settings.SyncPlace)
        {
            case SyncPlace.GoogleDrive:
                GoogleSignIn google = Google ?? throw new InvalidOperationException(L.T("Google Drive was not connected."));
                return new FolderSyncStore(new GoogleDriveFolder(Http, cancellation => google.AccessAsync(GoogleToken ?? throw new GoogleSignedOutException(), cancellation)));

            case SyncPlace.Sftp:
                Guid host = settings.SyncHost ?? throw new InvalidOperationException(L.T("No sync server is set."));
                string path = settings.SyncFolder ?? string.Empty;
                if (_folder is not { } last || last.Host != host || last.Path != path)
                    _folder = last = (host, path, new SftpSyncFolder(path, cancellation => LogInAsync(host, cancellation)));
                return new FolderSyncStore(last.Folder);

            default:
                return new SyncServerClient(Server ?? throw new InvalidOperationException(L.T("No sync server is set.")), ProofAsync);
        }
    }

    // Called on whichever thread sync works on. The login belongs to a window, which knows what was typed there.
    private Task<Elio.Connections.SftpConnection> LogInAsync(Guid id, CancellationToken cancellation) => Dispatcher.UIThread.InvokeAsync(() =>
    {
        HostEntry host = AppServices.Library.Hosts.FirstOrDefault(h => h.Id == id)
            ?? throw new IOException(L.T("The server that keeps your synced data is no longer in the list. Turn sync off here and choose another place."));
        WorkspaceView window = OpenViews.Front?.Workspace ?? throw new SyncLoginNeededException();
        return window.ConnectSyncFolderAsync(host, _mayAsk, cancellation);
    });

    /// <summary>
    /// Looks into the place that is set, and says whether something is synced there already.
    /// </summary>
    /// <param name="mayAsk">Whether a login may ask the user something. No other dialog may be open then, or the question waits behind it.</param>
    public async Task<bool> ExistsAsync(bool mayAsk, CancellationToken cancellation)
    {
        _mayAsk = mayAsk;
        try
        {
            SyncEngine engine = Engine();
            return await Task.Run(() => engine.ExistsAsync(cancellation), cancellation);
        }
        finally
        {
            _mayAsk = false;
        }
    }

    // A sync code needs nobody's word for it: holding it is the proof.
    private Task<string> ProofAsync(CancellationToken cancellation) => Task.FromResult(AccountKey!);

    /// <param name="mayAsk">Whether the user asked for it and is there to answer what a login wants to know.</param>
    public async Task SyncNowAsync(bool mayAsk = false)
    {
        if (!IsOn) return;
        if (_running)
        {
            _again = true;
            return;
        }

        _running = true;
        _mayAsk = mayAsk;
        _sentSettings = false;
        try
        {
            do
            {
                _again = false;
                Report(L.T("Syncing..."));
                await Engine().SyncAsync(CancellationToken.None);
                LastSync = DateTime.Now;
                Report(L.T("Synced {0:HH:mm}", LastSync));
            }
            while (_again);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Report(L.T("Sync failed: {0}", ErrorText.Of(ex)));
        }
        finally
        {
            _running = _mayAsk = false;
            await RestAsync();
        }
    }

    /// <summary>Lets go of the connection to the server with the sync folder, which is made again when it is needed.</summary>
    public Task RestAsync() => _folder is { } used ? used.Folder.CloseAsync() : Task.CompletedTask;

    /// <summary>Stops syncing on this device and forgets its key. The stored copy stays for the other devices.</summary>
    public void TurnOff()
    {
        AppServices.Vault.SetLocal(DataKeyName, null);

        // Only this device lets go of Google. Withdrawing the permission there would sign out the others too.
        SetGoogleToken(null);
        (AppServices.Settings.SyncPlace, AppServices.Settings.SyncServer, AppServices.Settings.SyncHost, AppServices.Settings.SyncFolder) = (default, null, null, null);
        AppServices.SaveSettings();
        Report(string.Empty);
    }

    /// <summary>
    /// What this device holds, in the form it is synced and backed up in: a copy that shares nothing with the live
    /// library. Called on the UI thread, where the library changes.
    /// </summary>
    /// <param name="withSecrets">Whether the vault's passwords and keys are in it.</param>
    internal static SyncDocument Snapshot(bool withSecrets)
    {
        HostLibrary library = AppServices.Library;
        var document = new SyncDocument
        {
            Hosts = library.Hosts,
            Groups = library.Groups,
            Snippets = library.Snippets,
            Identities = library.Identities,
            Deleted = library.Deleted,
            KnownHosts = AppServices.KnownHosts.Entries.ToDictionary(p => p.Key, p => p.Value),
            Workspaces = AppServices.Workspaces.Workspaces,
            WorkspacesDeleted = AppServices.Workspaces.Deleted,
        };

        if (withSecrets)
        {
            document.Secrets = AppServices.Vault.Entries.ToDictionary(p => p.Key, p => p.Value);
            document.SecretsDeleted = AppServices.Vault.Deleted.ToDictionary(p => p.Key, p => p.Value);
        }

        // Copied before anything else can touch it.
        return document.Clone();
    }

    /// <summary>
    /// Makes this device hold what a merge came to, whether the other side of the merge was the sync server or a
    /// backup file, or an earlier state of this device it goes back to. Called on the UI thread.
    /// </summary>
    /// <param name="withSecrets">Whether the merge covered the vault. Without that, the vault is left as it is.</param>
    internal void Put(SyncDocument merged, bool withSecrets)
    {
        // What was changed here a moment ago is kept as it is, before something from elsewhere comes on top of it.
        AppServices.EarlierStates.KeepWhatWaits();

        _applying = true;
        try
        {
            HostLibrary library = AppServices.Library;
            library.Hosts.Clear();
            library.Hosts.AddRange(merged.Hosts);
            library.Groups.Clear();
            library.Groups.AddRange(merged.Groups);
            library.Snippets.Clear();
            library.Snippets.AddRange(merged.Snippets);
            library.Identities.Clear();
            library.Identities.AddRange(merged.Identities);
            library.Deleted = merged.Deleted;
            AppServices.SaveLibrary();

            // Nothing about workspaces in what came back means nobody has synced any yet; the ones here stay.
            if (merged.Workspaces is not null)
            {
                AppServices.Workspaces.Workspaces.Clear();
                AppServices.Workspaces.Workspaces.AddRange(merged.Workspaces);
                AppServices.Workspaces.Deleted = merged.WorkspacesDeleted ?? [];
                AppServices.SaveWorkspaces();
            }

            AppServices.KnownHosts.Merge(merged.KnownHosts);
            if (withSecrets) AppServices.Vault.Replace(merged.Secrets, merged.SecretsDeleted);
        }
        finally
        {
            _applying = false;
        }

        // Deleting a server takes its password with it, on every device. One that could not see into its vault while it
        // deleted the server, or does not sync its passwords, sends only the first half of that.
        AppServices.ForgetSecretsOfDeleted();
    }

    /// <summary>
    /// Makes this device take the settings a sync came to, where the user has them follow. Called on the UI thread.
    /// </summary>
    private void PutSettings(Dictionary<string, SyncedSetting>? merged)
    {
        var (changed, hasNews) = AppServices.FollowedSettings.Apply(merged, DateTime.UtcNow);
        if (changed)
        {
            // Saving tells every terminal to take its look again, and must not be taken for a change made here.
            _applying = true;
            try
            {
                AppServices.SaveSettings();
            }
            finally
            {
                _applying = false;
            }
        }

        // What this device has and the merged copy lacks goes out in another round, and in one only: a round that
        // asked for the next every time would never let the sync end.
        if (hasNews && !_sentSettings)
        {
            _sentSettings = true;
            _again = true;
        }
    }

    /// <summary>What this device holds as a sync sees it: the library, and the settings where they follow the user.</summary>
    private static SyncDocument SnapshotForSync()
    {
        SyncDocument document = Snapshot(AppServices.Settings.SyncSecrets);
        document.Settings = AppServices.FollowedSettings.Capture();
        return document;
    }

    /// <summary>Reads and writes the app's own state for the engine.</summary>
    private sealed class AppLocal(SyncCoordinator owner) : ISyncLocal
    {
        // What the last capture held, to see at applying whether anything changed here in the meantime.
        private byte[]? _captured;

        public SyncDocument Capture() => Dispatcher.UIThread.Invoke(() =>
        {
            SyncDocument document = SnapshotForSync();
            _captured = document.ToBytes();
            return document;
        });

        public void Apply(SyncDocument merged) => Dispatcher.UIThread.Invoke(() =>
        {
            // The library may have changed here while the server was asked, a server added or edited. What was merged
            // from the copy taken before would replace that change and lose it, so it is merged in once more, the same
            // way, and the next round takes it to the server.
            SyncDocument now = SnapshotForSync();
            if (_captured is null || !now.ToBytes().AsSpan().SequenceEqual(_captured))
            {
                merged = SyncMerge.Merge(now, merged, DateTime.UtcNow);
                owner._again = true;
            }

            owner.Put(merged, AppServices.Settings.SyncSecrets);
            owner.PutSettings(merged.Settings);
        });

        public byte[]? LoadDataKey() => AppServices.Vault.GetLocal(DataKeyName) is { } text ? Convert.FromBase64String(text) : null;

        public void SaveDataKey(byte[]? key) => AppServices.Vault.SetLocal(DataKeyName, key is null ? null : Convert.ToBase64String(key));
    }
}
