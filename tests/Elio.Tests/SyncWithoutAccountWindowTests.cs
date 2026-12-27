using System.Security.Cryptography;
using Avalonia.Controls;
using Elio.Core;
using Elio.Sync;
using Elio.UI;

namespace Elio.Tests;

/// <summary>The ways into sync from the window: none of them needs an account anywhere.</summary>
[Collection(WindowCollection.Name)]
public sealed class SyncWithoutAccountWindowTests(WindowFixture app)
{
    [Fact]
    public void BeforeSyncIsOn_ADeviceIsEitherTheFirstOrJoinsWithACode() => app.Run(window =>
    {
        window.Run(L.T("Sync"));

        window.Find<Button>("sync-first", window.Dialogs);
        window.Find<Button>("sync-join", window.Dialogs);
        Assert.Empty(window.All<Button>("sync-sign-in", window.Dialogs));
        window.Click(window.Find<Button>("secondary", window.Dialogs));
    });

    [Fact]
    public void ACodeThatCarriesNoSyncCode_IsRefused() => app.Run(window =>
    {
        // A device that synced through an account left the key without saying which store it opens.
        RunningSyncServer server = Task.Run(() => RunningSyncServer.StartAsync()).GetAwaiter().GetResult();
        string? before = AppServices.Settings.SyncServer;
        try
        {
            string code = SyncPairing.NewLinkCode();
            var link = new SyncPairing.DeviceLink(null, RandomNumberGenerator.GetBytes(32));
            Task.Run(() => SyncPairing.OfferLinkAsync(server.Address, code, link)).GetAwaiter().GetResult();

            window.Run(L.T("Sync"));
            window.Click(window.Find<Button>("sync-server-toggle", window.Dialogs));
            window.Find<TextBox>("sync-server", window.Dialogs).Text = server.Address.ToString();
            window.Click(window.Find<Button>("sync-join", window.Dialogs));
            window.Find<TextBox>("sync-code", window.Dialogs).Text = code;
            window.Click(window.Find<Button>("primary", window.Dialogs));

            window.Until(() => window.All<TextBlock>("sync-error", window.Dialogs).Count > 0, "the code to be turned down");
            Assert.StartsWith("That is not a code Elio knows.", window.Find<TextBlock>("sync-error", window.Dialogs).Text);
            Assert.False(AppServices.Sync.IsOn);
            Assert.Equal(before, AppServices.Settings.SyncServer);
            window.Click(window.Find<Button>("dialog-close", window.Dialogs));
        }
        finally
        {
            Task.Run(async () => await server.DisposeAsync()).GetAwaiter().GetResult();
        }
    });
}
