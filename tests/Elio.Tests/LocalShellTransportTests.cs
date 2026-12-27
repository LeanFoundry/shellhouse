using System.Text.RegularExpressions;
using Elio.Connections;

namespace Elio.Tests;

/// <summary>Programs on a real pseudo terminal of the system the tests run on.</summary>
public sealed class LocalShellTransportTests
{
    private static Task<string> OutputOfAsync(string commandLine, int columns, int rows) => ProgramStandIn.OutputOfAsync(LocalShellTransport.Start(commandLine, columns, rows));

    /// <summary>
    /// The size is passed on again only when it changes, so one that did not arrive at the start stays wrong until then.
    /// macOS refuses a size that comes too early, and a shell there took its terminal to be 0 by 0.
    /// </summary>
    [Fact]
    public async Task AProgramKnowsTheSizeOfItsTerminal_WithoutAResize()
    {
        string said = await OutputOfAsync(OperatingSystem.IsWindows() ? "cmd.exe /d /c mode con" : "sh -c \"sleep 0.3; stty size\"", 111, 33);

        // Without what Windows adds to move the cursor, which has numbers of its own.
        string text = Regex.Replace(said, @"\x1b\[[0-9;?]*[ -/]*[@-~]", " ");
        Assert.Matches(@"\b33\D+111\b", text);
    }

    [Fact]
    public async Task AProgramThatEndsAtOnce_KeepsItsOutput()
    {
        for (int i = 0; i < 20; i++) Assert.Contains($"line-{i}", await OutputOfAsync(OperatingSystem.IsWindows() ? $"cmd.exe /d /c echo line-{i}" : $"echo line-{i}", 80, 25));
    }
}
