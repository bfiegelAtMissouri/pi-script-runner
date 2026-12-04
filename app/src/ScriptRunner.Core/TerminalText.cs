using System.Text;

namespace ScriptRunner.Core;

/// <summary>
/// Shows one line of terminal output as a terminal would: a carriage return goes back to the start of the line,
/// backspace and cursor movement (ESC [ n D, ESC [ n C) move back and forward, ESC [ K erases to the end of the
/// line, and later characters type over earlier ones. This is how a line editor (CircuitPython's >>> prompt, a Pi's
/// terminal) redraws a line as keys are typed. Other escape sequences and control characters are removed.
/// </summary>
public static class TerminalText
{
    /// <summary>The line as it looks, or the text unchanged when it has no controls.</summary>
    public static string Render(string text)
    {
        if (!text.Any(c => c < ' ' && '\t' != c || '\x7f' == c))
        {
            return text;
        }
        var shown = new StringBuilder(text.Length);
        int cursor = 0;
        for (int i = 0; i < text.Length; ++i)
        {
            char c = text[i];
            switch (c)
            {
                case '\r':
                    cursor = 0;
                    break;
                case '\b':
                    cursor = Math.Max(0, cursor - 1);
                    break;
                case '\x1b':
                    i = Escape(text, i, shown, ref cursor);
                    break;
                case '\t':
                    Put(shown, ref cursor, ' ');
                    while (0 != cursor % 8)
                    {
                        Put(shown, ref cursor, ' ');
                    }
                    break;
                default:
                    if (' ' <= c && '\x7f' != c)
                    {
                        Put(shown, ref cursor, c);
                    }
                    break;
            }
        }
        return shown.ToString();
    }

    private static void Put(StringBuilder shown, ref int cursor, char c)
    {
        while (shown.Length < cursor)
        {
            shown.Append(' ');
        }
        if (cursor < shown.Length)
        {
            shown[cursor] = c;
        }
        else
        {
            shown.Append(c);
        }
        ++cursor;
    }

    /// <summary>Acts on the escape sequence at <paramref name="start"/>; returns the index of its last character.</summary>
    private static int Escape(string text, int start, StringBuilder shown, ref int cursor)
    {
        if (text.Length <= start + 1)
        {
            return start;                                   // unfinished: wait for the rest
        }
        if ('[' != text[start + 1])
        {
            return start + 1;                               // a two-character sequence
        }
        int end = start + 2;
        while (end < text.Length && !('@' <= text[end] && text[end] <= '~'))
        {
            ++end;
        }
        if (text.Length <= end)
        {
            return text.Length - 1;                         // unfinished
        }
        string parameter = text[(start + 2)..end];
        int count = int.TryParse(parameter, System.Globalization.NumberStyles.None,
                                 System.Globalization.CultureInfo.InvariantCulture, out int n) ? Math.Max(1, n) : 1;
        switch (text[end])
        {
            case 'D':
                cursor = Math.Max(0, cursor - count);
                break;
            case 'C':
                cursor += count;
                break;
            case 'K' when 0 == parameter.Length || "0" == parameter:
                if (cursor < shown.Length)
                {
                    shown.Length = cursor;
                }
                break;
            case 'K' when "2" == parameter:
                shown.Clear();
                break;
        }
        return end;
    }
}
