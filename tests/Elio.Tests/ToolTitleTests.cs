using Elio.Terminal;

namespace Elio.Tests;

/// <summary>What the title of a terminal says about the AI tool in it.</summary>
public sealed class ToolTitleTests
{
    [Theory]
    [InlineData("\u2733 Claude Code", ToolActivity.Waiting)]
    [InlineData("\u25d0 Claude Code", ToolActivity.Working)]
    [InlineData("\u25d1 Mktemp temporary file creation", ToolActivity.Working)]
    [InlineData("\u2802 Claude Code", ToolActivity.Working)]
    [InlineData("Claude Code", ToolActivity.None)]
    [InlineData("", ToolActivity.None)]
    [InlineData("\u2733", ToolActivity.None)]
    [InlineData("\u2733star", ToolActivity.None)]
    [InlineData("me@web-1: ~/src", ToolActivity.None)]
    [InlineData(@"C:\Windows\system32\wsl.exe", ToolActivity.None)]
    public void TheSignBeforeTheTitle_SaysWhatTheToolDoes(string title, ToolActivity activity) => Assert.Equal(activity, ToolTitle.Read(title));

    [EngineFact]
    public async Task ATurningSign_IsToldOnce()
    {
        await using var terminal = new TerminalSession(new ScriptedTransport(), 40, 4);
        var told = new List<ToolActivity>();
        terminal.ActivityChanged += told.Add;

        foreach (string title in new[] { "\u25d0 a", "\u25d1 a", "\u25d0 b", "\u2733 b", "\u2733 c", "" })
            terminal.Feed(System.Text.Encoding.UTF8.GetBytes($"\u001b]0;{title}\u0007"));

        Assert.Equal([ToolActivity.Working, ToolActivity.Waiting, ToolActivity.None], told);
    }
}
