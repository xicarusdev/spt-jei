using System;
using System.Collections.Generic;
using System.Linq;

namespace XicarusJei;

public sealed class Query
{
    sealed class Term { public char Field; public bool Not, Exact; public string Plain, Tight; public double Price; public bool[] Means; public byte[] Close; }
    sealed class All { public readonly List<Term> Terms = new(); public string Joined; }
    readonly List<All> either = new();
    public bool Empty => either.Count == 0;
    internal (char sign, int from, string key)? Tail { get; private set; }

    public static Query Parse(string text) => Parse(text, SearchIndex.None);
    internal static Query Parse(string text, SearchIndex index)
    {
        var q = new Query(); var all = new All(); var i = 0; text ??= "";
        void Close()
        {
            if (all.Terms.Count > 0) { var words = all.Terms.Where(t => t.Field == 0 && !t.Not && !t.Exact).ToList(); if (words.Count > 1) all.Joined = string.Concat(words.Select(t => t.Tight)); q.either.Add(all); }
            all = new All();
        }
        while (i < text.Length)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '|') { Close(); i++; continue; }
            var t = new Term();
            if (c == '-' && i + 1 < text.Length && !char.IsWhiteSpace(text[i + 1])) { t.Not = true; c = text[++i]; }
            var begin = i; if (c is '@' or '#' or '<' or '>') { t.Field = c; i++; }
            string word; var quoted = i < text.Length && text[i] == '"';
            if (quoted)
            {
                var end = text.IndexOf('"', i + 1); if (end < 0) end = text.Length;
                word = text.Substring(i + 1, end - i - 1); i = Math.Min(text.Length, end + 1);
            }
            else word = Next(text, ref i);
            if (t.Field is '<' or '>') { if (Text.Amount(word) is { } price) { t.Price = price; all.Terms.Add(t); } continue; }
            t.Plain = Text.Fold(word); t.Tight = Text.Joined(t.Plain);
            if (t.Field == 0 && t.Plain.Length == 24 && t.Plain.All(char.IsAsciiHexDigit)) { t.Field = 'i'; all.Terms.Add(t); continue; }
            if (t.Field == 0) { t.Exact = quoted; if (quoted ? t.Plain.Length > 0 : t.Tight.Length > 0) all.Terms.Add(t); continue; }
            if (!quoted && t.Tight.Length > 0)
            {
                var said = " " + string.Join(' ', Tags.Split(word)); var at = i;
                while (at < text.Length && text[at] == ' ')
                {
                    var to = at + 1; if (to < text.Length && (text[to] is '@' or '#' or '<' or '>' or '"' or '|' || text[to] == '-' && to + 1 < text.Length && text[to + 1] != ' ')) break;
                    var more = Tags.Split(Next(text, ref to)); if (more.Count > 0) { var so = said + " " + string.Join(' ', more); if (!index.Goes(t.Field, so)) break; said = so; i = to; } else if (to == at + 1) break; at = to;
                }
                t.Tight = said.Replace(" ", "");
            }
            if (i == text.Length && !quoted && (text.Length == begin + 1 || !char.IsWhiteSpace(text[^1]))) q.Tail = (t.Field, begin, t.Tight);
            if (t.Tight.Length == 0) continue;
            t.Means = index.Means(t.Field, t.Tight); all.Terms.Add(t);
        }
        Close(); return q;
    }
    static string Next(string text, ref int i) { var from = i; while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] != '|') i++; return text[from..i]; }

    internal const int Tiers = 18; const int Near0 = 6;
    internal int Rank(Row r, Entry e)
    {
        if (either.Count == 0) return 0; var best = -1;
        foreach (var all in either)
        {
            var worst = 0;
            foreach (var t in all.Terms)
            {
                var one = Rank(r, e, t); if (t.Not) { if (one >= 0) { worst = -1; break; } continue; }
                if (one < 0) { worst = -1; break; } if (one > worst) worst = one;
            }
            if (worst > 0 && all.Joined != null) { var one = In(r.Tight, all.Joined, r.Begins); if (one >= 0 && one < worst) worst = one; }
            if (worst >= 0 && (best < 0 || worst < best)) best = worst;
        }
        return best;
    }
    static int Rank(Row r, Entry e, Term t)
    {
        switch (t.Field)
        {
            case '<': return e?.Flea > 0 && e.Flea < t.Price ? 0 : -1;
            case '>': return e?.Flea > 0 && e.Flea > t.Price ? 0 : -1;
            case 'i': return r.Id == t.Plain ? 0 : -1;
            case '@': return t.Means[r.Mod] ? 0 : -1;
            case '#': foreach (var n in r.Tags) if (t.Means[n]) return 0; return -1;
        }
        var at = In(r.Plain, t.Plain, null); if (t.Exact) return at;
        if (at != 0 && t.Tight.Length > 1) { var b = In(r.Tight, t.Tight, r.Begins); if (b >= 0 && (at < 0 || b < at)) at = b; }
        if (at >= 0) return at;
        return r.Category.Contains(t.Plain, StringComparison.Ordinal) ? 4 : -1;
    }

    internal bool Closer(SearchIndex index, bool nothing)
    {
        var any = false; foreach (var all in either) foreach (var t in all.Terms) if (t.Field == 0 && !t.Not && !t.Exact && (nothing ? t.Tight.Length > 2 : t.Tight.Length > 5)) { t.Close = index.Closest(t.Tight); first = nothing; any = true; }
        return any;
    }
    bool first;
    internal int Near(Row r, Entry e)
    {
        var best = -1;
        foreach (var all in either)
        {
            var sum = 0; var whole = false;
            foreach (var t in all.Terms)
            {
                var one = Rank(r, e, t); if (t.Not) { if (one >= 0) { sum = -1; break; } continue; } if (one >= 0) continue;
                var far = 9; if (t.Close != null) { foreach (var w in r.Words) if (t.Close[w] < far) far = t.Close[w]; if (far < 9 && r.Brief >= 0 && t.Close[r.Brief] == far) whole = true; if (far == 9 && first && Initials(r.Letters, t.Tight)) far = 0; }
                if (far == 9) { sum = -1; break; } sum += far;
            }
            if (sum < 0) continue; sum = Near0 + Math.Min(sum * 2 + (whole ? 0 : 1), Tiers - Near0 - 1); if (best < 0 || sum < best) best = sum;
        }
        return best;
    }
    static bool Initials(string lines, string word) { for (var i = lines.IndexOf(word, StringComparison.Ordinal); i >= 0; i = lines.IndexOf(word, i + 1, StringComparison.Ordinal)) if (i == 0 || lines[i - 1] == '\n') return true; return false; }

    static int In(string lines, string word, bool[] begins)
    {
        var best = -1;
        for (var i = lines.IndexOf(word, StringComparison.Ordinal); i >= 0; i = lines.IndexOf(word, i + 1, StringComparison.Ordinal))
        {
            var starts = i == 0 || lines[i - 1] == '\n'; var end = i + word.Length;
            if (starts && (end == lines.Length || lines[end] == '\n')) return 0;
            var r = starts ? 1 : begins != null ? begins[i] ? 2 : 9 : !char.IsLetterOrDigit(lines[i - 1]) ? 2 : 3; if (r == 9) continue;
            if (best < 0 || r < best) best = r;
        }
        return best;
    }
}

public sealed class Catalog
{
    List<Entry> all = new();
    Dictionary<string, Entry> byKey = new(), byId = new();
    public IReadOnlyList<Entry> All => all;
    public int Version { get; private set; }

    SearchIndex index = SearchIndex.None;

    public void Set(IEnumerable<Entry> entries, SearchData data = null) => Take(Prepare(entries, data));
    public sealed class Roster { internal List<Entry> all = new(); internal Dictionary<string, Entry> byKey = new(), byId = new(); internal SearchIndex index; }
    public void Take(Roster r) { all = r.all; byKey = r.byKey; byId = r.byId; index = r.index; Version++; }
    public static Roster Prepare(IEnumerable<Entry> entries, SearchData data = null)
    {
        var r = new Roster(); var (all, byKey, byId) = (r.all, r.byKey, r.byId);
        foreach (var e in entries) if (byKey.TryAdd(e.Key, e)) { all.Add(e); if (e.Kind == "item" && e.BuildId==null) byId[e.Id] = e; }
        all.Sort(static (a, b) =>
        {
            var c = a.Order.CompareTo(b.Order); if (c != 0) return c;
            c = string.CompareOrdinal(a.CategoryKey, b.CategoryKey); if (c != 0) return c;
            c = string.CompareOrdinal(a.Plain, b.Plain); if (c!=0) return c;
            c=string.CompareOrdinal(a.Id,b.Id);
            return c!=0 ? c : string.CompareOrdinal(a.Key,b.Key);
        });
        r.index = SearchIndex.Make(all, byId, data); return r;
    }
    public Entry Get(string key) => key != null && byKey.TryGetValue(key, out var e) ? e : null;
    public Entry Item(string id) => id != null && byId.TryGetValue(id, out var e) ? e : null;

    public List<Entry> Find(string text, Func<Entry, bool> also = null)
    {
        var q = Query.Parse(text, index);
        if (q.Empty) return also == null ? new List<Entry>(all) : all.Where(also).ToList();
        var tiers = new List<Entry>[Query.Tiers]; var rows = index.Rows; var n = 0; var best = 9;
        for (var i = 0; i < all.Count; i++)
        {
            var r = q.Rank(rows[i], all[i]); if (r < 0 || also != null && !also(all[i])) continue;
            (tiers[r] ??= new()).Add(all[i]); n++; if (r < best) best = r;
        }
        if (n < Little && q.Closer(index, best > 2)) for (var i = 0; i < all.Count; i++)
        {
            if (n > 0 && q.Rank(rows[i], all[i]) >= 0) continue;
            var r = q.Near(rows[i], all[i]); if (r >= 0 && (also == null || also(all[i]))) (tiers[r] ??= new()).Add(all[i]);
        }
        var found = new List<Entry>(n); foreach (var t in tiers) if (t != null) found.AddRange(t); return found;
    }
    const int Little = 10;
    public List<Pick> Hints(string typed) => index.Hints(typed);
    internal IEnumerable<string> TagsOf(Entry e) => index.Of(e)?.Tags.Select(t => index.Tags[t].Name) ?? Enumerable.Empty<string>();
}

public static class Pages
{
    public static int Count(int things, int size) => things <= 0 || size <= 0 ? 1 : (things + size - 1) / size;
    public static int Turn(int page, int by, int count) => count <= 1 ? 0 : ((page + by) % count + count) % count;
    public static int Clamp(int page, int count) => Math.Clamp(page, 0, Math.Max(0, count - 1));
}
