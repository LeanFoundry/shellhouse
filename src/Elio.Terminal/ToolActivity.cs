using System.Text.RegularExpressions;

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
/// Qwen Code uses the same signs, Codex a spinner in braille and words for a question, Gemini CLI
/// signs of its own, and omp a sign between its letter and the title.
/// The title comes through WSL and SSH, where the tool is not among the processes of this computer.
/// </remarks>
public static partial class ToolTitle
{
    public static ToolActivity Read(string title) => Read(title, out _);

    /// <summary>What a program calls its work, without the sign. Empty for a title that only says where a shell is.</summary>
    /// <remarks>
    /// Many shells set "user@host: folder" at each prompt, and Windows gives a new console the path of its program. The
    /// name the user saved says more than either.
    /// </remarks>
    public static string NameIn(string title)
    {
        Read(title, out string name);
        name = name.Trim();
        return Prompt().IsMatch(name) || name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? string.Empty : name;
    }

    [GeneratedRegex(@"^[^\s@:]+@[^\s@:]+:")]
    private static partial Regex Prompt();

    private static ToolActivity Read(string title, out string name)
    {
        name = title;

        // Codex, whose exclamation mark blinks.
        if (title.StartsWith("[ ! ] Action Required", StringComparison.Ordinal) || title.StartsWith("[ . ] Action Required", StringComparison.Ordinal))
        {
            name = title[6..];
            return ToolActivity.Waiting;
        }

        // omp: the sign stands after its letter, with nothing behind it until the session has a name.
        if (title.StartsWith("\u03c0 ", StringComparison.Ordinal) && title.Length > 2 && (title.Length == 3 || title[3] == ' '))
        {
            ToolActivity omp = title[2] switch
            {
                '>' or '!' => ToolActivity.Waiting,

                // The still sign of a console where turning is costly, as WSL's, and then each kind of spinner it has.
                ':' or '-' or '\\' or '|' or '/' or '\u25cb' or '\u25cf' or '\u25d1' or '\u25d4' or '\u25d5' or (>= '\u2801' and <= '\u28ff') => ToolActivity.Working,
                _ => ToolActivity.None,
            };
            if (omp != ToolActivity.None) name = title.Length > 4 ? title[4..] : "omp";
            return omp;
        }

        // Codex puts a dot before its spinner while it listens to the microphone.
        if (title.StartsWith("\u25cf ", StringComparison.Ordinal)) title = title[2..];
        if (title.Length < 2) return ToolActivity.None;

        // Qwen Code asks for its sign to be drawn as text, with a character that is not seen.
        int after = title[1] == '\ufe0e' ? 2 : 1;

        // A sign stands alone. Without the space it is the first letter of a name.
        if (title.Length <= after || title[after] != ' ') return ToolActivity.None;

        // Gemini CLI leaves two spaces. Some of its signs are common in the prompts of a shell, which leave one.
        bool two = title.Length > after + 1 && title[after + 1] == ' ';
        ToolActivity activity = title[0] switch
        {
            '\u2733' => ToolActivity.Waiting,

            // Half circles, and the dots of a spinner in braille.
            >= '\u25d0' and <= '\u25d3' or >= '\u2801' and <= '\u28ff' => ToolActivity.Working,

            // A star with four points, and a clock.
            '\u2726' or '\u23f2' when two => ToolActivity.Working,

            // A raised hand, and a diamond.
            '\u270b' or '\u25c7' when two => ToolActivity.Waiting,
            _ => ToolActivity.None,
        };
        if (activity != ToolActivity.None) name = title[(after + 1)..];
        return activity;
    }
}
