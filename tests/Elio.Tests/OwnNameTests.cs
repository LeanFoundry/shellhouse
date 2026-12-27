using System.Runtime.InteropServices;
using Elio.Core;
using Elio.Sync;

namespace Elio.Tests;

/// <summary>What keeps this app apart from the Elio it was made from, so that both can be installed and run side by side.</summary>
public sealed class OwnNameTests
{
    [Fact]
    public void DataFolder_IsNotElios() => Assert.Equal("Shellhouse", Path.GetFileName(ElioPaths.UsualDirectory));

    [Fact]
    public void ALinkForElio_IsNotTaken()
    {
        const string code = "N5P43-CTFNS-CFHJP-4Y659";
        Assert.True(SyncLink.TryParse($"shellhouse://sync/{code}", out _, out _));
        Assert.False(SyncLink.TryParse($"elio://sync/{code}", out _, out _));
        Assert.Equal(LaunchKind.Connect, LaunchRequest.Parse(["shellhouse://connect/web"]).Kind);
        Assert.Equal(LaunchKind.Invalid, LaunchRequest.Parse(["elio://connect/web"]).Kind);
    }

    [Fact]
    public void AnUpdate_IsLookedForUnderTheOwnName()
    {
        Assert.Equal("shellhouse-win-x64.zip", UpdateTarget.For(OSPlatform.Windows, Architecture.X64)!.AssetName);
        Assert.Equal("shellhouse", UpdateTarget.For(OSPlatform.Linux, Architecture.X64)!.ProgramName);
    }

    [Theory]
    [InlineData("backup.shellhouse-backup")]
    [InlineData("backup.elio-backup")]
    public void ABackup_CanBePickedWithEitherEnding(string name) =>
        Assert.Contains(new[] { BackupFile.Extension, BackupFile.ElioExtension }, ending => name.EndsWith(ending, StringComparison.Ordinal));

    [Fact]
    public void TheLightThemeOfElio_IsTheLightThemeHere() => Assert.Equal("Shellhouse Light", Elio.Terminal.TerminalTheme.Named("Elio Light").Name);
}
