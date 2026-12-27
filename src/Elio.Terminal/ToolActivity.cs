namespace Elio.Terminal;

/// <summary>What an AI tool in a terminal says it is doing.</summary>
public enum ToolActivity
{
    /// <summary>No tool says anything.</summary>
    None,
    Working,

    /// <summary>It has finished, or has a question. Its title does not say which.</summary>
    Waiting,
}

/// <summary>Reads what an AI tool is doing from the title it gives the terminal.</summary>
/// <remarks>
/// Claude Code puts a sign before its title: a turning circle while it works, and a star once it is the user's turn.
/// The title comes through WSL and SSH, where the tool is not among the processes of this computer.
/// </remarks>
public static class ToolTitle
{
    private const char Star = '\u2733';

    public static ToolActivity Read(string title)
    {
        // A sign stands alone. Without the space it is the first letter of a name.
        if (title.Length < 2 || title[1] != ' ') return ToolActivity.None;
        return title[0] switch
        {
            Star => ToolActivity.Waiting,

            // Half circles, and the dots of a spinner in braille that other versions turn instead.
            >= '\u25d0' and <= '\u25d3' or >= '\u2801' and <= '\u28ff' => ToolActivity.Working,
            _ => ToolActivity.None,
        };
    }
}
