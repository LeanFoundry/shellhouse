namespace Elio.Terminal;

/// <summary>What the programs in a terminal say they are doing with the Program Status Protocol (OSC 7501).</summary>
/// <remarks>
/// Every program can use it, and no title has to be understood for it. A program with several jobs reports each under an
/// id of its own, with "/" between a job and its parts. The one without an id is the program itself. The engine has
/// checked the reports. See https://www.superlogical.com/rex/docs/build/program-status.
/// </remarks>
internal sealed class ProgramStatuses
{
    // GhosttyProgramStatusState
    private const int Idle = 0;
    private const int Working = 1;
    private const int Done = 2;
    private const int Blocked = 3;
    private const int Failed = 4;
    private const int Clear = 5;

    // The number the protocol names. The one that was not heard of for the longest time makes room.
    private const int Most = 256;

    private readonly List<(string Id, int State)> _reports = [];

    /// <summary>All of them as one, or null when none is known. Someone who waits for the user counts before one that works.</summary>
    public ToolActivity? Activity =>
        _reports.Count == 0 ? null
        : _reports.Any(r => r.State == Blocked) || _reports.TrueForAll(r => r.State != Working) ? ToolActivity.Waiting
        : ToolActivity.Working;

    public void Report(string id, int state)
    {
        if (state == Clear)
        {
            _reports.RemoveAll(r => id.Length == 0 || r.Id == id || r.Id.StartsWith(id + "/", StringComparison.Ordinal));
            return;
        }

        if (state is < Idle or > Failed) return;
        _reports.RemoveAll(r => r.Id == id);
        if (_reports.Count == Most) _reports.RemoveAt(0);
        _reports.Add((id, state));
    }

    /// <summary>The shell is back at its prompt, so nothing runs or waits any more. What was finished is still to be seen.</summary>
    public void Prompt() => _reports.RemoveAll(r => r.State is not (Done or Failed));

    public void Reset() => _reports.Clear();

    /// <summary>The user is there and has seen what was finished.</summary>
    public void Seen() => _reports.RemoveAll(r => r.State is Done or Failed);
}
