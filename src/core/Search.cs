using System;
using System.Collections.Generic;
using System.Linq;

namespace XicarusJei;

// What is typed into the search field, in JEI's way: every word has to fit, "a b" is that text exactly, -word leaves out, a | b
// is either,
// >50k and <1.2m look at the flea price, @ looks at the mod, # at the tags (core/Tags.cs). A plain word looks at name and short
// name, then at the category.
// When that finds little or nothing, words that are nearly right count too.
public sealed class Query
{
    // Field: the sign, 0 a plain word, i the number of an item
    sealed class Term
    {
        public char Field;
        public bool Not, Exact;
        public string Plain, Tight;
        public double Price;
        public bool[] Means;
        public byte[] Close;
    }

    // Joined: words that stand side by side, without the space between them: "sl 15" is first of all "sl15"
    sealed class All
    {
        public readonly List<Term> Terms = new();
        public string Joined;
    }

    readonly List<All> either = new();
    public bool Empty => either.Count == 0;
    // the text ends in the middle of a word after # or @: which sign, where it begins, what is there of it
    internal (char sign, int from, string key)? Tail { get; private set; }

    public static Query Parse(string text) => Parse(text, SearchIndex.None);
    internal static Query Parse(string text, SearchIndex index)
    {
        var q = new Query();
        var all = new All();
        var i = 0;
        text ??= "";
        void Close()
        {
            if (all.Terms.Count > 0)
            {
                var words = all.Terms.Where(t => t.Field == 0 && !t.Not && !t.Exact).ToList();
                if (words.Count > 1)
                    all.Joined = string.Concat(words.Select(t => t.Tight));
                q.either.Add(all);
            }

            all = new All();
        }

        while (i < text.Length)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            if (c == '|')
            {
                Close();
                i++;
                continue;
            }

            var term = new Term();
            if (c == '-' && i + 1 < text.Length && !char.IsWhiteSpace(text[i + 1]))
            {
                term.Not = true;
                c = text[++i];
            }

            var begin = i;
            if (c is '@' or '#' or '<' or '>')
            {
                term.Field = c;
                i++;
            }

            string word;
            var quoted = i < text.Length && text[i] == '"';
            if (quoted)
            {
                var end = text.IndexOf('"', i + 1);
                if (end < 0)
                    end = text.Length;
                word = text.Substring(i + 1, end - i - 1);
                i = Math.Min(text.Length, end + 1);
            }
            else
                word = Next(text, ref i);
            if (term.Field is '<' or '>')
            {
                if (Text.Amount(word)is { } price)
                {
                    term.Price = price;
                    all.Terms.Add(term);
                }

                continue;
            }

            term.Plain = Text.Fold(word);
            term.Tight = Text.Joined(term.Plain);
            if (term.Field == 0 && term.Plain.Length == 24 && term.Plain.All(char.IsAsciiHexDigit))
            {
                term.Field = 'i';
                all.Terms.Add(term);
                continue;
            }

            if (term.Field == 0)
            {
                term.Exact = quoted;
                if (quoted ? term.Plain.Length > 0 : term.Tight.Length > 0)
                    all.Terms.Add(term);
                continue;
            }

            // the name of a mod can have spaces: the words after it belong to it as long as there is a name that goes on like
            // that
            if (!quoted && term.Tight.Length > 0)
            {
                var said = " " + string.Join(' ', Tags.Split(word));
                var at = i;
                while (at < text.Length && text[at] == ' ')
                {
                    var to = at + 1;
                    if (to < text.Length
                        && (text[to] is '@' or '#' or '<' or '>' or '"' or '|'
                            || text[to] == '-' && to + 1 < text.Length && text[to + 1] != ' '))
                        break;
                    var more = Tags.Split(Next(text, ref to));
                    if (more.Count > 0)
                    {
                        var textSo = said + " " + string.Join(' ', more);
                        if (!index.Goes(term.Field, textSo))
                            break;
                        said = textSo;
                        i = to;
                    }
                    else if (to == at + 1)
                        break;
                    at = to;
                }

                term.Tight = said.Replace(" ", "");
            }

            if (i == text.Length && !quoted && (text.Length == begin + 1 || !char.IsWhiteSpace(text[^1])))
                q.Tail = (term.Field, begin, term.Tight);
            if (term.Tight.Length == 0)
                continue; // a lone sign does nothing yet
            term.Means = index.Means(term.Field, term.Tight);
            all.Terms.Add(term);
        }

        Close();
        return q;
    }

    static string Next(string text, ref int i)
    {
        var from = i;
        while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] != '|')
            i++;
        return text[from..i];
    }

    internal const int Tiers = 18;
    const int Near0 = 6;
    // 0: a name is it, 1: a name begins with it, 2: a word of a name begins with it, 3: a name has it, 4: only the category
    // fits, -1: does not fit. Signs only say yes or no
    internal int Rank(Row r, Entry e)
    {
        if (either.Count == 0)
            return 0;
        var best = -1;
        foreach (var all in either)
        {
            var worst = 0;
            foreach (var term in all.Terms)
            {
                var one = Rank(r, e, term);
                if (term.Not)
                {
                    if (one >= 0)
                    {
                        worst = -1;
                        break;
                    }

                    continue;
                }

                if (one < 0)
                {
                    worst = -1;
                    break;
                }

                if (one > worst)
                    worst = one;
            }

            if (worst > 0 && all.Joined != null)
            {
                var one = In(r.Tight, all.Joined, r.Begins);
                if (one >= 0 && one < worst)
                    worst = one;
            }

            if (worst >= 0 && (best < 0 || worst < best))
                best = worst;
        }

        return best;
    }

    static int Rank(Row r, Entry e, Term t)
    {
        switch (t.Field)
        {
            case '<':
                return e?.Flea > 0 && e.Flea < t.Price ? 0 : -1;
            case '>':
                return e?.Flea > 0 && e.Flea > t.Price ? 0 : -1;
            case 'i':
                return r.Id == t.Plain ? 0 : -1;
            case '@':
                return t.Means[r.Mod] ? 0 : -1;
            case '#':
                foreach (var n in r.Tags)
                    if (t.Means[n])
                        return 0;
                return -1;
        }

        var at = In(r.Plain, t.Plain, null);
        if (t.Exact)
            return at;
        if (at != 0 && t.Tight.Length > 1)
        {
            var b = In(r.Tight, t.Tight, r.Begins);
            if (b >= 0 && (at < 0 || b < at))
                at = b;
        }

        if (at >= 0)
            return at;
        return r.Category.Contains(t.Plain, StringComparison.Ordinal) ? 4 : -1;
    }

    // makes the words ready that may be only nearly right. False: there is none, a second look finds nothing more. nothing: the
    // first look has found nothing that is a word of a name
    internal bool Closer(SearchIndex index, bool nothing)
    {
        var any = false;
        foreach (var all in either)
            foreach (var term in all.Terms)
                if (term.Field == 0 && !term.Not && !term.Exact && (nothing ? term.Tight.Length > 2 : term.Tight.Length > 5))
                {
                    term.Close = index.Closest(term.Tight);
                    first = nothing;
                    any = true;
                }

        return any;
    }

    bool first;
    // for what did not fit at first: 6 the first letters of its words, then the more slips the later, a short name that is
    // nearly it before a word in a name. -1: no
    internal int Near(Row r, Entry e)
    {
        var best = -1;
        foreach (var all in either)
        {
            var sum = 0;
            var whole = false;
            foreach (var term in all.Terms)
            {
                var one = Rank(r, e, term);
                if (term.Not)
                {
                    if (one >= 0)
                    {
                        sum = -1;
                        break;
                    }

                    continue;
                }

                if (one >= 0)
                    continue;
                var far = 9;
                if (term.Close != null)
                {
                    foreach (var w in r.Words)
                        if (term.Close[w] < far)
                            far = term.Close[w];
                    if (far < 9 && r.Brief >= 0 && term.Close[r.Brief] == far)
                        whole = true;
                    if (far == 9 && first && Initials(r.Letters, term.Tight))
                        far = 0;
                }

                if (far == 9)
                {
                    sum = -1;
                    break;
                }

                sum += far;
            }

            if (sum < 0)
                continue;
            sum = Near0 + Math.Min(sum * 2 + (whole ? 0 : 1), Tiers - Near0 - 1);
            if (best < 0 || sum < best)
                best = sum;
        }

        return best;
    }

    static bool Initials(string lines, string word)
    {
        for (var i = lines.IndexOf(word, StringComparison.Ordinal); i >= 0; i = lines.IndexOf(
            word,
            i + 1,
            StringComparison.Ordinal))
            if (i == 0 || lines[i - 1] == '\n')
                return true;
        return false;
    }

    // name and short name stand on a line each. begins: where a word began in what has no spaces any more, only from there on it
    // counts
    static int In(string lines, string word, bool[] begins)
    {
        var best = -1;
        for (var i = lines.IndexOf(word, StringComparison.Ordinal); i >= 0; i = lines.IndexOf(
            word,
            i + 1,
            StringComparison.Ordinal))
        {
            var starts = i == 0 || lines[i - 1] == '\n';
            var end = i + word.Length;
            if (starts && (end == lines.Length || lines[end] == '\n'))
                return 0;
            var r = starts ? 1 : begins != null ? begins[i] ? 2 : 9 : !char.IsLetterOrDigit(lines[i - 1]) ? 2 : 3;
            if (r == 9)
                continue;
            if (best < 0 || r < best)
                best = r;
        }

        return best;
    }
}

// all entries of all sources, in order, and the lists made from them
public sealed class Catalog
{
    List<Entry> all = new();
    Dictionary<string, Entry> byKey = new(), byId = new();
    public IReadOnlyList<Entry> All => all;
    public int Version { get; private set; }

    SearchIndex index = SearchIndex.None;

    public void Set(IEnumerable<Entry> entries, SearchData data = null) => Take(Prepare(entries, data));
    // a finished list. It can be made on another thread and is taken over at once
    public sealed class Roster
    {
        internal List<Entry> all = new();
        internal Dictionary<string, Entry> byKey = new(), byId = new();
        internal SearchIndex index;
    }

    public void Take(Roster r)
    {
        all = r.all;
        byKey = r.byKey;
        byId = r.byId;
        index = r.index;
        Version++;
    }

    public static Roster Prepare(IEnumerable<Entry> entries, SearchData data = null)
    {
        var roster = new Roster();
        var(all, byKey, byId) = (roster.all, roster.byKey, roster.byId);
        foreach (var entry in entries)
            if (byKey.TryAdd(entry.Key, entry))
            {
                all.Add(entry);
                if (entry.Kind == "item" && entry.BuildId == null)
                    byId[entry.Id] = entry;
            }

        all.Sort(static (a, b) =>
        {
            var c = a.Order.CompareTo(b.Order);
            if (c != 0)
                return c;
            c = string.CompareOrdinal(a.CategoryKey, b.CategoryKey);
            if (c != 0)
                return c;
            c = string.CompareOrdinal(a.Plain, b.Plain);
            if (c != 0)
                return c;
            c = string.CompareOrdinal(a.Id, b.Id);
            return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
        });
        roster.index = SearchIndex.Make(all, byId, data);
        return roster;
    }

    public Entry Get(string key) => key != null && byKey.TryGetValue(key, out var entry) ? entry : null;
    public Entry Item(string id) => id != null && byId.TryGetValue(id, out var entry) ? entry : null;

    // the best first. What is only nearly right comes last, and only when there is little else
    public List<Entry> Find(string text, Func<Entry, bool> also = null)
    {
        var query = Query.Parse(text, index);
        if (query.Empty)
            return also == null ? new List<Entry>(all) : all.Where(also).ToList();
        var tiers = new List<Entry>[Query.Tiers];
        var rows = index.Rows;
        var n = 0;
        var best = 9;
        for (var i = 0; i < all.Count; i++)
        {
            var r = query.Rank(rows[i], all[i]);
            if (r < 0 || also != null && !also(all[i]))
                continue;
            (tiers[r] ??= new()).Add(all[i]);
            n++;
            if (r < best)
                best = r;
        }

        if (n < Little && query.Closer(index, best > 2))
            for (var i = 0; i < all.Count; i++)
            {
                if (n > 0 && query.Rank(rows[i], all[i]) >= 0)
                    continue;
                var r = query.Near(rows[i], all[i]);
                if (r >= 0 && (also == null || also(all[i])))
                    (tiers[r] ??= new()).Add(all[i]);
            }

        var found = new List<Entry>(n);
        foreach (var entries in tiers)
            if (entries != null)
                found.AddRange(entries);
        return found;
    }

    const int Little = 10;
    // what can follow after # or @ at the end of what is typed. Empty: nothing to choose
    public List<Pick> Hints(string typed) => index.Hints(typed);
    // the tags of an entry, for the tests and whoever wants to show them
    internal IEnumerable<string> TagsOf(Entry e)
        => index.Of(e)?.Tags.Select(t => index.Tags[t].Name) ?? Enumerable.Empty<string>();
}

public static class Pages
{
    public static int Count(int things, int size) => things <= 0 || size <= 0 ? 1 : (things + size - 1) / size;
    // going past either end comes in at the other one, as in JEI
    public static int Turn(int page, int by, int count) => count <= 1 ? 0 : ((page + by) % count + count) % count;
    public static int Clamp(int page, int count) => Math.Clamp(page, 0, Math.Max(0, count - 1));
}
