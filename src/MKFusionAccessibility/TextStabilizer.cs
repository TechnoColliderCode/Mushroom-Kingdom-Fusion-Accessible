using System.Collections.Generic;
using System.Text;

namespace MKFusionAccessibility;

internal sealed class TextStabilizer
{
    private readonly int _required;
    private string _candidate = string.Empty;
    private int _count;
    private string _spoken = string.Empty;

    public TextStabilizer(int required) => _required = required < 1 ? 1 : required;

    /// <summary>Returns true when <paramref name="text"/> is stable and new (should be spoken).</summary>
    public bool Feed(string text)
    {
        if (text.Length == 0)
        {
            _candidate = string.Empty;
            _count = 0;
            return false;
        }

        if (text == _candidate) _count++;
        else { _candidate = text; _count = 1; }

        if (_count >= _required && text != _spoken)
        {
            _spoken = text;
            return true;
        }
        return false;
    }

    public static string Normalize(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

        var parts = new List<string>();
        foreach (var line in raw.Split('\n'))
        {
            string clean = CollapseSpaces(line);
            if (clean.Length > 0) parts.Add(clean);
        }
        return string.Join(", ", parts);
    }

    private static string CollapseSpaces(string s)
    {
        var sb = new StringBuilder(s.Length);
        bool lastSpace = false;
        foreach (char c in s)
        {
            if (char.IsWhiteSpace(c))
            {
                if (!lastSpace) { sb.Append(' '); lastSpace = true; }
            }
            else
            {
                sb.Append(c);
                lastSpace = false;
            }
        }
        return sb.ToString().Trim();
    }
}
