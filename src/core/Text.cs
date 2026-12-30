#nullable disable
using System.Globalization;
using System.Text;

namespace XicarusJei;

static class Text
{
    public static string Fold(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var b = new StringBuilder(s.Length);
        foreach (var c in Whole(s).Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(char.ToLowerInvariant(c));
        return b.ToString();
    }
    public static string Whole(string s)
    {
        for (var i = 0; i < s.Length; i++)
        {
            if (!char.IsSurrogate(s[i])) continue;
            if (i + 1 < s.Length && char.IsSurrogatePair(s[i], s[i + 1])) { i++; continue; }
            var c = s.ToCharArray(); for (; i < c.Length; i++) if (char.IsSurrogate(c[i])) { if (i + 1 < c.Length && char.IsSurrogatePair(c[i], c[i + 1])) i++; else c[i] = '?'; }
            return new string(c);
        }
        return s;
    }
    public static string Bare(string s) => s == null ? "" : s.IndexOfAny(marks) < 0 ? s : s.Replace("<", "").Replace(">", "");
    static readonly char[] marks = { '<', '>' };
    public static string Tight(string s) => Joined(Fold(s));
    public static string Joined(string folded)
    {
        var whole = true; foreach (var c in folded) if (!char.IsLetterOrDigit(c)) { whole = false; break; } if (whole) return folded;
        var b = new StringBuilder(folded.Length); foreach (var c in folded) if (char.IsLetterOrDigit(c)) b.Append(c); return b.ToString();
    }
    public static string Number(long n) => n.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', ' ');
    public static string Brief(long n)
    {
        var a = System.Math.Abs(n); if (a < 1000) return n.ToString(CultureInfo.InvariantCulture); var (by, sign) = a < 999_950 ? (1e3, "k") : a < 999_950_000 ? (1e6, "M") : (1e9, "B");
        var v = n / by; return v.ToString(System.Math.Abs(v) < 99.95 ? "0.#" : "0", CultureInfo.InvariantCulture) + sign;
    }
    public static double? Amount(string s)
    {
        s = s.Trim().ToLowerInvariant().Replace(',', '.'); var by = 1.0; if (s.EndsWith('k')) by = 1e3; else if (s.EndsWith('m')) by = 1e6; if (by > 1) s = s[..^1];
        return double.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) ? v * by : null;
    }
    public static string Time(double seconds) { var s = (long)System.Math.Round(seconds); return $"{s / 3600:00}:{s / 60 % 60:00}:{s % 60:00}"; }
}
