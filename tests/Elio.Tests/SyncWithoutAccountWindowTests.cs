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
    public void BeforeSyncIsOn_APlaceIsChosen_AndOnAServerADeviceIsTheFirstOrJoins() => app.Run(window =>
    {
        window.Run(L.T("Sync"));

        window.Find<Button>("sync-place-sftp", window.Dialogs);
        window.Click(window.Find<Button>("sync-place-server", window.Dialogs));
        window.Find<Button>("sync-first", window.Dialogs);
        window.Find<Button>("sync-join", window.Dialogs);
        window.Click(window.Find<Button>("dialog-close", window.Dialogs));
    });

    [Theory]
    [InlineData("", "Enter a valid server address.")]
    [InlineData("http://sync.example.com", "The sync server's address has to start with https://")]
    [InlineData("https://sync.elio.sh", "Elio's own servers are not used.")]
    [InlineData("https://Elio.SH./", "Elio's own servers are not used.")]
    public void AnAddressThatCannotBeUsed_GoesNoFurther(string address, string why) => app.Run(window =>
    {
        window.Run(L.T("Sync"));
        window.Click(window.Find<Button>("sync-place-server", window.Dialogs));
        window.Find<TextBox>("sync-server", window.Dialogs).Text = address;
        window.Click(window.Find<Button>("sync-first", window.Dialogs));

        Assert.StartsWith(why, window.Find<TextBlock>("sync-error", window.Dialogs).Text);
        window.Click(window.Find<Button>("dialog-close", window.Dialogs));
    });

    [Fact]
    public void TheServersOfElio_AreNeverUsed_EvenWhenTheSettingsNameThem()
    {
        AppSettings settings = AppServices.Settings;
        (string? sync, string? share) = (settings.SyncServer, settings.ShareServer);
        try
        {
            settings.SyncServer = settings.ShareServer = "https://sync.elio.sh/";
            Assert.Null(AppServices.Sync.Server);
            Assert.Null(AppServices.Sync.RelayServer);

            settings.ShareServer = "https://notelio.sh/";
            Assert.Equal("https://notelio.sh/", AppServices.Sync.RelayServer?.ToString());
        }
        finally
        {
            (settings.SyncServer, settings.ShareServer) = (sync, share);
        }
    }

    [Fact]
    public void AFolderOnAServer_AsksForTheLogin_AndComesBackWithWhatWentWrong() => app.Run(window =>
    {
        var host = new HostEntry { Name = "box", Address = "127.0.0.1", Port = 9, User = "me" };
        AppServices.Library.Hosts.Add(host);
        try
        {
            window.Run(L.T("Sync"));
            window.Click(window.Find<Button>("sync-place-sftp", window.Dialogs));
            window.Click(window.Find<Button>("primary", window.Dialogs));

            // The question comes in place of the sync window and not behind it, where nobody could answer.
            window.Until(() => window.All<TextBox>("secret", window.Dialogs).Count > 0, "the question for the password");
            Assert.Empty(window.All<TextBox>("sync-folder", window.Dialogs));
            window.Click(window.Find<Button>("secondary", window.Dialogs));

            window.Until(() => window.All<TextBox>("sync-folder", window.Dialogs).Count > 0, "the sync window to come back");
            Assert.Equal("shellhouse-sync", window.Find<TextBox>("sync-folder", window.Dialogs).Text);
            Assert.Equal(L.T("Login cancelled."), window.Find<TextBlock>("sync-error", window.Dialogs).Text);
            Assert.False(AppServices.Sync.IsOn);
            window.Click(window.Find<Button>("dialog-close", window.Dialogs));
        }
        finally
        {
            AppServices.Library.Hosts.Remove(host);
            AppServices.Sync.TurnOff();
        }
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
            window.Click(window.Find<Button>("sync-place-server", window.Dialogs));
            window.Find<TextBox>("sync-server", window.Dialogs).Text = server.Address.ToString();
            window.Click(window.Find<Button>("sync-join", window.Dialogs));
            window.Find<TextBox>("sync-code", window.Dialogs).Text = code;
            window.Click(window.Find<Button>("primary", window.Dialogs));

            window.Until(() => window.All<TextBlock>("sync-error", window.Dialogs).Count > 0, "the code to be turned down");
            Assert.StartsWith("That is not a code Shellhouse knows.", window.Find<TextBlock>("sync-error", window.Dialogs).Text);
            Assert.False(AppServices.Sync.IsOn);
            Assert.Equal(before, AppServices.Settings.SyncServer);
            window.Click(window.Find<Button>("dialog-close", window.Dialogs));
        }
        finally
        {
            Task.Run(async () => await server.DisposeAsync()).GetAwaiter().GetResult();
        }
    });

    [Fact]
    public void ChangingThePassword_AsksForTheLoginOfTheServerWithTheFolder() => app.Run(window =>
    {
        var host = new HostEntry { Name = "box", Address = "127.0.0.1", Port = 9, User = "me" };
        AppServices.Library.Hosts.Add(host);
        (AppServices.Settings.SyncPlace, AppServices.Settings.SyncHost, AppServices.Settings.SyncFolder) = (SyncPlace.Sftp, host.Id, "sync");
        AppServices.Sync.SetDataKey(RandomNumberGenerator.GetBytes(32));
        try
        {
            window.Run(L.T("Sync"));
            window.Click(window.Find<Button>("sync-password", window.Dialogs));
            for (int time = 0; time < 2; time++)
            {
                window.Until(() => window.All<TextBox>("secret", window.Dialogs) is [{ Text: null or "" }], "the question for the new password");
                window.Find<TextBox>("secret", window.Dialogs).Text = "correct horse battery";
                window.Click(window.Find<Button>("primary", window.Dialogs));
            }

            // The third question is the server's.
            window.Until(() => window.All<TextBox>("secret", window.Dialogs) is [{ Text: null or "" }], "the question for the login");
            window.Click(window.Find<Button>("secondary", window.Dialogs));
            window.Until(() => WindowDriver.Texts(window.Dialogs).Contains(L.T("Login cancelled.")), "the reason it was not changed");
            window.Click(window.Find<Button>("primary", window.Dialogs));
        }
        finally
        {
            AppServices.Sync.TurnOff();
            AppServices.Library.Hosts.Remove(host);
        }
    });

    [Fact]
    public void AGoogleSignInThatWasNotFinished_IsForgottenWithTheWindow() => app.Run(window =>
    {
        window.Run(L.T("Sync"));
        AppServices.Sync.SetGoogleToken("left over");
        window.Click(window.Find<Button>("dialog-close", window.Dialogs));

        window.Until(() => AppServices.Sync.GoogleToken is null, "the sign-in to be forgotten");
    });
}
