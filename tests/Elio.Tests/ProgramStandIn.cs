using System.Runtime.InteropServices;
using System.Text;
using Elio.Connections;

namespace Elio.Tests;

/// <summary>Stands in for a program that is run: this assembly, run by .NET, or one on a pseudo terminal.</summary>
internal static class ProgramStandIn
{
    /// <summary>The program that runs this assembly: the dotnet host the tests themselves were started with.</summary>
    public static string DotnetHost()
    {
        if (Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host && File.Exists(host)) return host;

        string root = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
        return Path.Combine(root, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
    }

    /// <summary>Reads what a program prints until it ends.</summary>
    public static async Task<string> OutputOfAsync(LocalShellTransport program)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using (program)
        {
            using var output = new MemoryStream();
            byte[] buffer = new byte[4096];
            int count;
            while ((count = await program.ReadAsync(buffer, limit.Token)) > 0) output.Write(buffer, 0, count);
            return Encoding.UTF8.GetString(output.ToArray());
        }
    }
}
