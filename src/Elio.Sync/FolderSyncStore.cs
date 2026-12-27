using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Elio.Core;

namespace Elio.Sync;

/// <summary>One file of a folder that sync keeps its data in.</summary>
/// <param name="Id">What the folder finds the file by: a path, or an id of its own.</param>
public sealed record SyncFolderFile(string Id, string Name);

/// <summary>
/// A folder that only stores files, on a server reached by SFTP or in a cloud drive. A file that was made shows up at
/// once for everyone, and only when all of it is there. What goes wrong comes as an <see cref="IOException"/> or an
/// <see cref="HttpRequestException"/>.
/// </summary>
public interface ISyncFolder
{
    Task<IReadOnlyList<SyncFolderFile>> ListAsync(CancellationToken cancellation);

    /// <summary>What is in a file, or null if it is gone.</summary>
    Task<byte[]?> ReadAsync(SyncFolderFile file, CancellationToken cancellation);

    Task<SyncFolderFile> CreateAsync(string name, byte[] content, CancellationToken cancellation);

    /// <summary>Removes a file. One that is gone already is no error.</summary>
    Task DeleteAsync(SyncFolderFile file, CancellationToken cancellation);
}

/// <summary>Keeps the encrypted copy in a plain folder, with no server that watches over the versions.</summary>
/// <remarks>
/// Each upload is a new file with its version in the name. After writing one, a device looks at the folder again: if
/// another device wrote the same version meanwhile, it takes its own back and starts over with what is there now. Of two
/// devices that write at the same moment, at least one sees the other's file, so never do both believe they won. Both may
/// step back, and the random wait before the next try settles that.
/// </remarks>
public sealed class FolderSyncStore(ISyncFolder folder, Func<TimeSpan, CancellationToken, Task>? wait = null) : ISyncStore
{
    private const string Prefix = "vault-";
    private const string Suffix = ".json";

    // How often a folder with two files of one version is looked at again before one of them is taken to be a leftover
    // of a device that stopped in the middle.
    private const int Looks = 8;
    private static readonly TimeSpan BetweenLooks = TimeSpan.FromMilliseconds(400);

    private readonly Func<TimeSpan, CancellationToken, Task> _wait = wait ?? Task.Delay;

    // The file that was read last, and all there were of its version. A version number alone does not say which file is
    // meant: one that was taken back leaves its number to the next.
    private (long Version, string Name, HashSet<string> All)? _read;

    /// <summary>The version in a file's name, or null for a file that is not one of these.</summary>
    internal static long? VersionOf(string name)
    {
        if (!name.StartsWith(Prefix, StringComparison.Ordinal) || !name.EndsWith(Suffix, StringComparison.Ordinal)) return null;

        string[] parts = name[Prefix.Length..^Suffix.Length].Split('-');
        return parts.Length == 2 && parts[1].Length > 0 && parts[1].All(char.IsAsciiHexDigitLower)
            && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out long version) && version > 0
            ? version : null;
    }

    private static string NewName(long version) =>
        string.Create(CultureInfo.InvariantCulture, $"{Prefix}{version:D10}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8))}{Suffix}");

    private async Task<List<(SyncFolderFile File, long Version)>> VersionsAsync(CancellationToken cancellation) =>
        (await folder.ListAsync(cancellation).ConfigureAwait(false))
            .Where(file => VersionOf(file.Name) is not null)
            .Select(file => (file, VersionOf(file.Name)!.Value))
            .ToList();

    public async Task<StoredVault?> GetAsync(CancellationToken cancellation)
    {
        for (int look = 1; ; look++)
        {
            List<(SyncFolderFile File, long Version)> files = await VersionsAsync(cancellation).ConfigureAwait(false);
            if (files.Count == 0) return null;

            long newest = files.Max(f => f.Version);
            List<SyncFolderFile> candidates = files.Where(f => f.Version == newest).Select(f => f.File).OrderBy(f => f.Name, StringComparer.Ordinal).ToList();

            // Two of one version: two devices are writing right now, and one of the files is about to go.
            if (candidates.Count == 1 || look >= Looks)
            {
                // Gone between the listing and the reading means that a newer one has taken its place.
                byte[]? content = await folder.ReadAsync(candidates[0], cancellation).ConfigureAwait(false);
                if (content is not null)
                {
                    _read = (newest, candidates[0].Name, candidates.Select(f => f.Name).ToHashSet(StringComparer.Ordinal));
                    return Parse(content, newest);
                }

                if (look >= Looks) throw new IOException(L.T("The synced data keeps changing. Try again in a moment."));
            }

            await _wait(BetweenLooks, cancellation).ConfigureAwait(false);
        }
    }

    private static StoredVault Parse(byte[] content, long version)
    {
        try
        {
            if (JsonSerializer.Deserialize(content, SyncWireJson.Default.StoredVault) is { Keyring.Length: > 0, Data.Length: > 0 } stored)
            {
                stored.Version = version;
                return stored;
            }
        }
        catch (JsonException)
        {
            // Said below, together with a file that is JSON and nothing of ours.
        }

        throw new InvalidDataException(L.T("The synced data is damaged."));
    }

    public async Task<long> PutAsync(VaultUpload upload, CancellationToken cancellation)
    {
        List<(SyncFolderFile File, long Version)> before = await VersionsAsync(cancellation).ConfigureAwait(false);
        if (before.Select(f => f.Version).DefaultIfEmpty(0).Max() != upload.ExpectedVersion) throw new SyncConflictException();
        if (_read is var (readVersion, name, all) && readVersion == upload.ExpectedVersion)
        {
            List<string> there = before.Where(f => f.Version == readVersion).Select(f => f.File.Name).ToList();
            if (!there.Contains(name) || there.Exists(f => !all.Contains(f))) throw new SyncConflictException();
        }

        long version = upload.ExpectedVersion + 1;
        byte[] content = JsonSerializer.SerializeToUtf8Bytes(new StoredVault { Version = version, Keyring = upload.Keyring, Data = upload.Data }, SyncWireJson.Default.StoredVault);
        SyncFolderFile mine = await folder.CreateAsync(NewName(version), content, cancellation).ConfigureAwait(false);

        List<(SyncFolderFile File, long Version)> after = await VersionsAsync(cancellation).ConfigureAwait(false);
        if (after.Any(f => f.Version >= version && f.File.Name != mine.Name))
        {
            // Not to be stopped halfway: a file left behind would hold up every other device.
            await folder.DeleteAsync(mine, CancellationToken.None).ConfigureAwait(false);
            await _wait(TimeSpan.FromMilliseconds(RandomNumberGenerator.GetInt32(100, 1500)), cancellation).ConfigureAwait(false);
            throw new SyncConflictException();
        }

        foreach ((SyncFolderFile file, _) in after.Where(f => f.Version < version))
        {
            try
            {
                await folder.DeleteAsync(file, cancellation).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException)
            {
                // The upload is done. An old file that stays is never read, and the next upload tries again.
            }
        }

        return version;
    }

    public async Task DeleteAsync(CancellationToken cancellation)
    {
        foreach ((SyncFolderFile file, _) in await VersionsAsync(cancellation).ConfigureAwait(false))
            await folder.DeleteAsync(file, cancellation).ConfigureAwait(false);
    }
}
