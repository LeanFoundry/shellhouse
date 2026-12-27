using Avalonia.Controls;
using Elio.UI;

namespace Elio.Tests;

/// <summary>A tab shows whether the AI tool in it is working or waits for the user, from the title the tool gives the terminal.</summary>
[Collection(WindowCollection.Name)]
public sealed class TabActivityTests(WindowFixture app)
{
    private static string Title(string text) => "\u001b]0;" + text + "\u0007";

    private static void Connect(WindowDriver window, GreetingServer server, int live)
    {
        _ = window.View.Workspace.OpenAsync(server.Entry);
        window.Until(() => window.View.Workspace.LiveConnections == live && server.Connections == 1, "the connection");
    }

    private static (int Working, int Waiting) Shown(WindowDriver window) => (window.All<Control>("tab-working").Count, window.All<Control>("tab-waiting").Count);

    [EngineFact]
    public void TheIcon_FollowsTheTitle_AndGoesWithTheTool() => app.Run(window =>
    {
        using var server = new GreetingServer();
        Connect(window, server, live: 1);
        Assert.Equal((0, 0), Shown(window));

        // The titles Claude Code 2.1.358 was seen to send, in this order.
        server.Say(Title("Claude Code"));
        server.Say(Title("\u2733 Claude Code"));
        window.Until(() => Shown(window) == (0, 1), "the icon of a tool that waits");

        server.Say(Title("\u25d0 Claude Code"));
        window.Until(() => Shown(window) == (1, 0), "the icon of a tool at work");

        server.Say(Title("\u2733 Mktemp temporary file creation"));
        window.Until(() => Shown(window) == (0, 1), "the icon of a tool that waits again");

        server.Say(Title(string.Empty));
        window.Until(() => Shown(window) == (0, 0), "no icon once the tool is gone");
    });

    [EngineFact]
    public void EachTab_ShowsItsOwn_AlsoAtTheBack() => app.Run(window =>
    {
        using var behind = new GreetingServer();
        using var front = new GreetingServer();
        Connect(window, behind, live: 1);
        Connect(window, front, live: 2);

        behind.Say(Title("\u25d1 Tests"));
        front.Say(Title("\u2733 Review"));
        window.Until(() => Shown(window) == (1, 1), "an icon on each tab");
    });

    [EngineFact]
    public void AConnectionThatEnds_TakesTheIconWithIt() => app.Run(window =>
    {
        using var server = new GreetingServer();
        Connect(window, server, live: 1);
        server.Say(Title("\u25d0 Tests"));
        window.Until(() => Shown(window) == (1, 0), "the icon of a tool at work");

        server.Break();
        window.Until(() => Shown(window) == (0, 0), "no icon on a terminal that ended");
    });

    private static bool Named(WindowDriver window, string name) => window.All<TextBlock>("tab-name").Any(t => t.Text == name);

    [EngineFact]
    public void TheTab_TakesTheTitleOfTheProgram_AndItsOwnNameBackAfterwards() => app.Run(window =>
    {
        using var server = new GreetingServer();
        Connect(window, server, live: 1);
        WorkspaceTab tab = window.View.Workspace.Tabs.Single();
        string saved = tab.Title;

        server.Say(Title("\u25d0 Fix the tests"));
        window.Until(() => tab.Title == "Fix the tests" && Named(window, "Fix the tests"), "the title of the tool on the tab");

        server.Say(Title("me@web-1: ~/src"));
        window.Until(() => tab.Title == saved && Named(window, saved), "the saved name at the prompt");

        tab.CustomTitle = "Mine";
        server.Say(Title("\u2733 Something else"));
        window.Until(() => Shown(window) == (0, 1), "the icon of a tool that waits");
        Assert.Equal("Mine", tab.Title);
    });

    [EngineFact]
    public void AToolThatWasKilled_LeavesNothingOnTheTab_OnceTheShellIsBackAtItsPrompt() => app.Run(window =>
    {
        using var server = new GreetingServer();
        Connect(window, server, live: 1);
        WorkspaceTab tab = window.View.Workspace.Tabs.Single();
        string saved = tab.Title;

        server.Say(Title("\u25d0 Fix the tests"));
        window.Until(() => Shown(window) == (1, 0) && tab.Title == "Fix the tests", "the icon of a tool at work");

        server.Say("\u001b]133;A\u0007$ ");
        window.Until(() => Shown(window) == (0, 0) && tab.Title == saved, "the tab of a plain shell");
    });
}
