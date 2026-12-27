using Avalonia.Controls;
using Elio.Core;
using Elio.UI;

namespace Elio.Tests;

/// <summary>Sharing a terminal where no server is set to pass it along.</summary>
[Collection(WindowCollection.Name)]
public sealed class ShareWithoutServerWindowTests(WindowFixture app)
{
    [Fact]
    public void ATerminal_GoesStraightToTheNetwork_AfterOneQuestion() => app.Run(window =>
    {
        if (AppServices.LocalShells.Count == 0) return;
        Assert.Null(AppServices.Sync.RelayServer);

        window.View.OpenLocalShell();
        window.Until(() => window.View.Workspace.Tabs.Count == 1 && window.View.Workspace.Tabs[0].AllPanes.OfType<TerminalPane>().Any(p => p.Shared is not null), "the shell to run");
        window.Run(L.T("Share this terminal / stop"));

        // What is asked says where the terminal goes, since a port is opened there.
        Button share = window.Find<Button>("primary", window.Dialogs);
        Assert.Equal(L.T("Share on my network"), share.Content);
        window.Click(share);

        // A computer on no network has nobody to share with, and says so.
        window.Until(() => window.All<Button>("copy-link", window.Dialogs).Count == 1 || WindowDriver.Texts(window.Dialogs).Contains(L.T("This computer is not on a network that others could reach it through.")), "the link");
        window.Click(window.Find<Button>("primary", window.Dialogs));
    });
}
