#nullable disable
using System.Globalization;
using System.Text;

namespace XicarusJei;

static class Text
{
    // lower case, no accents
    public static string Fold(string s)
    {
        if (string.IsNullOrEmpty(s))
            return "";
        var builder = new StringBuilder(s.Length);
        foreach (var c in Whole(s).Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                builder.Append(char.ToLowerInvariant(c));
        return builder.ToString();
    }

    // half of a letter that needs two (a cut emoji in a mod's name or in the search field) cannot be compared: it becomes a
    // question mark
    public static string Whole(string s)
    {
        for (var i = 0; i < s.Length; i++)
        {
            if (!char.IsSurrogate(s[i]))
                continue;
            if (i + 1 < s.Length && char.IsSurrogatePair(s[i], s[i + 1]))
            {
                i++;
                continue;
            }

            var c = s.ToCharArray();
            for (; i < c.Length; i++)
                if (char.IsSurrogate(c[i]))
                {
                    if (i + 1 < c.Length && char.IsSurrogatePair(c[i], c[i + 1]))
                        i++;
                    else
                        c[i] = '?';
                }

            return new string (c);
        }

        return s;
    }

    // a name between the color marks of a note: its own < and > would be read as marks
    public static string Bare(string s) => s == null ? "" : s.IndexOfAny(marks) < 0 ? s : s.Replace("<", "").Replace(">", "");
    static readonly char[] marks =
    {
        '<',
        '>'
    };
    // letters and digits only, so that "mp5sd" finds "MP5 SD" and "556x45" finds "5.56x45"
    public static string Tight(string s) => Joined(Fold(s));
    // the same for what is lower case and without accents already
    public static string Joined(string folded)
    {
        var whole = true;
        foreach (var c in folded)
            if (!char.IsLetterOrDigit(c))
            {
                whole = false;
                break;
            }

        if (whole)
            return folded;
        var builder = new StringBuilder(folded.Length);
        foreach (var c in folded)
            if (char.IsLetterOrDigit(c))
                builder.Append(c);
        return builder.ToString();
    }

    public static string Number(long n) => n.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', ' ');
    // 950, 12.4k, 1.2M
    public static string Brief(long n)
    {
        var a = System.Math.Abs(n);
        if (a < 1000)
            return n.ToString(CultureInfo.InvariantCulture);
        var(by, sign) = a < 999_950 ? (1e3, "k") : a < 999_950_000 ? (1e6, "M") : (1e9, "B");
        var v = n / by;
        return v.ToString(System.Math.Abs(v) < 99.95 ? "0.#" : "0", CultureInfo.InvariantCulture) + sign;
    }

    // 50000, 50k, 1.2m. Null: no number
    public static double? Amount(string s)
    {
        s = s.Trim().ToLowerInvariant().Replace(',', '.');
        var by = 1.0;
        if (s.EndsWith('k'))
            by = 1e3;
        else if (s.EndsWith('m'))
            by = 1e6;
        if (by > 1)
            s = s[..^1];
        return double.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) ? v * by : null;
    }

    // as the hideout shows it: 05:30:00
    public static string Time(double seconds)
    {
        var s = (long)System.Math.Round(seconds);
        return $"{s / 3600:00}:{s / 60 % 60:00}:{s % 60:00}";
    }
}
