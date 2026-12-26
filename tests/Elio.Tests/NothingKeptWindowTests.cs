using Avalonia.Controls;
using Elio.Core;
using Elio.UI;

namespace Elio.Tests;

/// <summary>
/// What Elio says where the vault keeps nothing, as on a Linux without a keyring: that a sign-in and sync are gone when it
/// closes, and before somebody goes through either.
/// </summary>
[Collection(WindowCollection.Name)]
public sealed class NothingKeptWindowTests(WindowFixture app)
{
    private static void WithoutAKeyring(Action test) => WhereTheVault(keeps: false, test);

    // The app has one vault for as long as it runs. On a Linux without secret-tool that one only has a place for its key if
    // the first test that asked anything of the app was one of the window.
    private static void WhereTheVault(bool keeps, Action test)
    {
        System.Reflection.FieldInfo available = typeof(Vault).GetField("_available", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?? throw new InvalidOperationException("The vault has nothing called _available any more. Name what says whether it keeps anything.");
        object? before = available.GetValue(AppServices.Vault);
        available.SetValue(AppServices.Vault, keeps);
        try
        {
            test();
        }
        finally
        {
            available.SetValue(AppServices.Vault, before);
        }
    }

    [Fact]
    public void SigningIn_SaysFirstThatItWillBeForgotten_AndCanBeLeftAtThat() => app.Run(window => WithoutAKeyring(() =>
    {
        window.Click(window.Find<Button>("localtonet-signin"));
        Assert.Contains(WindowDriver.Texts(window.Dialogs), text => text.StartsWith("There is nowhere safe to keep your sign-in on this device", StringComparison.Ordinal));

        // Nothing was asked of Localtonet yet, so there is nothing to wait for and nothing that can fail.
        window.Click(window.Find<Button>("secondary", window.Dialogs));
        Assert.False(window.Dialogs.IsVisible);
        Assert.False(AppServices.Localtonet.SignedIn);
    }));

    [Fact]
    public void TheSyncWindow_SaysThatSyncIsOffAgainAfterARestart_OnlyWhereItIs() => app.Run(window =>
    {
        WhereTheVault(keeps: true, () =>
        {
            window.Run(L.T("Sync"));
            window.Find<Button>("sync-first", window.Dialogs);
            Assert.Empty(window.All<TextBlock>("sync-not-kept", window.Dialogs));
            window.Click(window.Find<Button>("secondary", window.Dialogs));
        });

        WithoutAKeyring(() =>
        {
            window.Run(L.T("Sync"));
            Assert.StartsWith("There is nowhere safe to keep the key to your synced data on this device", window.Find<TextBlock>("sync-not-kept", window.Dialogs).Text);
            window.Click(window.Find<Button>("secondary", window.Dialogs));
        });
    });
}
