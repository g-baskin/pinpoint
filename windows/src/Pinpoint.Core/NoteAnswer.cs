using System.Text.RegularExpressions;

namespace Pinpoint.Core;

/// <summary>Reads the first phrase said or pasted into "Add more context?": "no" dismisses, a leading "yes" is dropped.</summary>
public static class NoteAnswer
{
    private static readonly string[] No = ["no", "nope", "skip", "cancel", "no thanks", "never mind"];
    private static readonly Regex Yes = new(@"^\s*(yes|yeah|yep|sure|ok|okay)\b[\s,.!]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Returns (Skip: true) for a refusal, else the note text with any leading "yes" removed and the first letter capitalised.</summary>
    public static (bool Skip, string Text) Interpret(string phrase)
    {
        var lower = phrase.Trim().Trim('.', ',', '!', '?', ';', ':').Trim().ToLowerInvariant();
        if (No.Contains(lower)) return (true, "");
        var m = Yes.Match(phrase);
        if (!m.Success) return (false, phrase);
        var t = phrase[m.Length..];
        return (false, t.Length > 0 ? char.ToUpperInvariant(t[0]) + t[1..] : t);
    }
}
