#nullable enable
namespace XicarusJei;

internal sealed class ModelFiles(Func<string,long> size, Func<IEnumerable<string>> names, string folder)
{
    readonly bool beside = Directory.Exists(folder);
    readonly Lazy<HashSet<string>> anyCase = new(() => new(names(), StringComparer.OrdinalIgnoreCase));
    readonly System.Collections.Concurrent.ConcurrentDictionary<string,bool> stock = new(StringComparer.OrdinalIgnoreCase);

    internal static string Beside(string root) => Path.GetFullPath(Path.Combine(root,"..","EscapeFromTarkov_Data","StreamingAssets","Windows"));

    internal bool Has(string? key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Contains("..") || key.Contains(':') || key.Contains('\\') || key.StartsWith('/')) return false;
        if (size(key)>0 || anyCase.Value.Contains(key)) return true;
        if (!beside) return true;
        return stock.GetOrAdd(key, Stock);
    }

    bool Stock(string key)
    {
        if (File.Exists(Path.Combine(folder,key))) return true;
        var at=folder;
        foreach (var part in key.Split('/'))
        {
            if (part.Length==0) return false;
            var next=Path.Combine(at,part);
            if (!Path.Exists(next))
            {
                try { next=Directory.EnumerateFileSystemEntries(at).FirstOrDefault(f=>Path.GetFileName(f).Equals(part,StringComparison.OrdinalIgnoreCase)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
                if (next==null) return false;
            }
            at=next;
        }
        return File.Exists(at);
    }
}
