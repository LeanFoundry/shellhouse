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

    // As the tools write them, from their own source code.
    [Theory]
    [InlineData("\u280b fix-tests | web", ToolActivity.Working)] // Codex
    [InlineData("\u25cf \u280b fix-tests", ToolActivity.Working)] // Codex, while it listens to the microphone
    [InlineData("[ ! ] Action Required | web", ToolActivity.Waiting)] // Codex, blinking between these two
    [InlineData("[ . ] Action Required | web", ToolActivity.Waiting)]
    [InlineData("\u2726  Reading files (web)", ToolActivity.Working)] // Gemini CLI
    [InlineData("\u23f2  Working\u2026 (web)", ToolActivity.Working)]
    [InlineData("\u270b  Action Required (web)", ToolActivity.Waiting)]
    [InlineData("\u25c7  Ready (web)", ToolActivity.Waiting)]
    [InlineData("\u25d0\ufe0e Qwen - web", ToolActivity.Working)] // Qwen Code
    [InlineData("\u2733\ufe0e Qwen - web", ToolActivity.Waiting)]
    [InlineData("\u03c0 : Fix tests", ToolActivity.Working)] // omp, in WSL and in others
    [InlineData("\u03c0 \u28e0 Fix tests", ToolActivity.Working)]
    [InlineData("\u03c0 \u25d4 Fix tests", ToolActivity.Working)]
    [InlineData("\u03c0 | Fix tests", ToolActivity.Working)]
    [InlineData("\u03c0 > Fix tests", ToolActivity.Waiting)]
    [InlineData("\u03c0 ! Fix tests", ToolActivity.Waiting)]
    [InlineData("\u03c0 >", ToolActivity.Waiting)]
    [InlineData("\u03c0: Fix tests", ToolActivity.None)] // omp, told not to say
    [InlineData("\u03c0 to a thousand places", ToolActivity.None)]
    [InlineData("\u2726 one space, as in a prompt", ToolActivity.None)]
    [InlineData("\u25cf recording", ToolActivity.None)]
    [InlineData("[ ! ] something else", ToolActivity.None)]
    [InlineData("OC | Fix tests", ToolActivity.None)] // OpenCode, which does not say
    public void OtherTools_AreUnderstoodToo(string title, ToolActivity activity) => Assert.Equal(activity, ToolTitle.Read(title));

    [Theory]
    [InlineData("\u2733 Fix the tests", "Fix the tests")]
    [InlineData("\u25cf \u280b fix-tests | web", "fix-tests | web")]
    [InlineData("[ . ] Action Required | web", "Action Required | web")]
    [InlineData("\u25c7  Ready (web)      ", "Ready (web)")]
    [InlineData("\u25d0\ufe0e Qwen - web", "Qwen - web")]
    [InlineData("\u03c0 : Fix tests", "Fix tests")]
    [InlineData("\u03c0 >", "omp")]
    [InlineData("notes.txt - VIM", "notes.txt - VIM")]
    [InlineData("me@web-1: ~/src", "")]
    [InlineData("me@web-1:~", "")]
    [InlineData(@"C:\Windows\system32\wsl.exe", "")]
    [InlineData("", "")]
    public void TheName_IsWithoutTheSign_AndNotWhatAShellSaysAtItsPrompt(string title, string name) => Assert.Equal(name, ToolTitle.NameIn(title));

    [EngineFact]
    public async Task ALongSign_IsReadFromTheTerminal()
    {
        await using var terminal = new TerminalSession(new ScriptedTransport(), 40, 4);
        terminal.Feed("\u001b]0;[ ! ] Action Required | web\u0007"u8.ToArray());

        Assert.Equal(ToolActivity.Waiting, terminal.Activity);
    }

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

    private static string Status(string pairs) => $"\u001b]7501;{pairs}\u001b\\";

    private static async Task AssertStatusesAsync(params (string Output, ToolActivity Activity)[] steps)
    {
        await using var terminal = new TerminalSession(new ScriptedTransport(), 40, 4);
        foreach ((string output, ToolActivity activity) in steps)
        {
            terminal.Feed(System.Text.Encoding.UTF8.GetBytes(output));
            Assert.True(terminal.Activity == activity, $"{output.Replace('\u001b', '^')}: {terminal.Activity}, not {activity}");
        }
    }

    [EngineFact]
    public Task AStatus_CountsBeforeTheTitle_UntilItIsCleared() => AssertStatusesAsync(
        ("\u001b]0;\u25d0 a\u0007", ToolActivity.Working),
        (Status("state=blocked:kind=question:app=any"), ToolActivity.Waiting),
        (Status("state=working:app=any"), ToolActivity.Working),
        ("\u001b]0;\u2733 a\u0007", ToolActivity.Working),
        (Status("state=done"), ToolActivity.Waiting),
        (Status("state=working"), ToolActivity.Working),
        (Status("state=error"), ToolActivity.Waiting),
        (Status("state=somethingnew"), ToolActivity.Waiting),
        (Status("state=working"), ToolActivity.Working),
        (Status("state=clear"), ToolActivity.Waiting),
        ("\u001b]0;\u0007", ToolActivity.None));

    /// <summary>What omp-lite is to send, all three signals at each step, and what is left once it has gone.</summary>
    [EngineFact]
    public async Task OmpLite_IsFollowedFromItsStartToItsEnd()
    {
        await using var terminal = new TerminalSession(new ScriptedTransport(), 40, 4);
        (string Output, ToolActivity Activity, string Title, ProgressState Progress)[] steps =
        [
            ("\u001b[22;2t\u001b]0;\u03c0 > web\u0007\u001b]9;4;0;\u0007" + Status("state=idle:app=omp-lite"), ToolActivity.Waiting, "web", ProgressState.None),
            ("\u001b]0;\u03c0 : web\u0007\u001b]9;4;3\u0007" + Status("state=working:app=omp-lite"), ToolActivity.Working, "web", ProgressState.Indeterminate),
            ("\u001b]0;\u03c0 ! web\u0007\u001b]9;4;4;100\u0007" + Status("state=blocked:kind=permission:app=omp-lite:msg=UnVuIGl0Pw=="), ToolActivity.Waiting, "web", ProgressState.Paused),
            ("\u001b]0;\u03c0 > web\u0007\u001b]9;4;0;\u0007" + Status("state=done:app=omp-lite"), ToolActivity.Waiting, "web", ProgressState.None),
            ("\u001b]0;\u0007\u001b[23;2t\u001b]9;4;0;\u0007" + Status("state=clear"), ToolActivity.None, string.Empty, ProgressState.None),
        ];

        foreach ((string output, ToolActivity activity, string title, ProgressState progress) in steps)
        {
            terminal.Feed(System.Text.Encoding.UTF8.GetBytes(output));
            Assert.Equal((activity, title, progress), (terminal.Activity, terminal.ProgramTitle, terminal.Progress.State));
        }
    }

    [EngineFact]
    public Task AWorkerThatIsBlocked_CountsBeforeTheOthers_AndIsClearedWithItsParent() => AssertStatusesAsync(
        (Status("state=working"), ToolActivity.Working),
        (Status("state=blocked:id=deploy/eu"), ToolActivity.Waiting),
        (Status("state=working:id=deployment"), ToolActivity.Waiting),
        (Status("state=clear:id=deploy"), ToolActivity.Working),
        (Status("state=done"), ToolActivity.Working),
        (Status("state=clear:id=deployment"), ToolActivity.Waiting));

    [EngineFact]
    public Task TheNextPrompt_EndsWhatRan_AndLeavesWhatIsDone() => AssertStatusesAsync(
        (Status("state=working"), ToolActivity.Working),
        ("\u001b]133;A\u0007", ToolActivity.None),
        (Status("state=done"), ToolActivity.Waiting),
        ("\u001b]133;A\u0007", ToolActivity.Waiting),
        ("\u001bc", ToolActivity.None));

    [EngineFact]
    public async Task WhatIsDone_IsSeenOnceTheUserPressesEnter()
    {
        await using var terminal = new TerminalSession(new ScriptedTransport(), 40, 4);
        terminal.Feed(System.Text.Encoding.UTF8.GetBytes(Status("state=done")));
        Assert.Equal(ToolActivity.Waiting, terminal.Activity);

        terminal.SendText("ls\r");
        Assert.Equal(ToolActivity.None, terminal.Activity);
    }

    [EngineFact]
    public async Task AskedWhetherItKnowsAboutStatuses_TheTerminalSaysYes()
    {
        var transport = new ScriptedTransport();
        await using var terminal = new TerminalSession(transport, 40, 4);
        terminal.Start();
        transport.Say(Status("?"));

        Assert.StartsWith("\u001b]7501;?", System.Text.Encoding.UTF8.GetString(await transport.HeardAsync()), StringComparison.Ordinal);
    }
}
