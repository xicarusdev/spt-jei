#nullable enable
namespace XicarusJei;

// Which mod made an item is only found out by reading files, and that can take seconds with many mods.
// So it is done once in the background. Until then the list is there without the names, nobody waits for it.
// first: what to look for as soon as it is known what the game itself has. Without it the first answer would have no names, and
// the next one would be another one because of them
internal sealed class ModScan(
    Func<HashSet<string>> vanilla,
    Func<HashSet<string>, Dictionary<string, string>> find,
    Action<string> trouble,
    Func<HashSet<string>, HashSet<string>>? first = null)
{
    const int Tries = 3;
    readonly object gate = new();
    HashSet<string>? wanted, namedFor, active;
    volatile HashSet<string>? game;
    volatile Dictionary<string, string> names = [];
    bool running;
    int faults;
    long version;

    // what the game itself has, null: not read yet
    internal HashSet<string>? Vanilla => game;

    // files are being read right now
    internal bool Works
    {
        get
        {
            lock (gate)
                return running;
        }
    }

    // another number whenever more is known
    internal ulong Version => (ulong)Interlocked.Read(ref version);

    internal void Start()
    {
        lock (gate)
            Go();
    }

    // what is known by now. Looks for the rest without waiting
    internal IReadOnlyDictionary<string, string> Names(HashSet<string> todo)
    {
        lock (gate)
        {
            // A menu refresh may poll while a provider is still being read.
            // Keep only the most recent different set, never the active scan again.
            if ((active ?? namedFor)?.SetEquals(todo) == true)
                wanted = null;
            else if (wanted?.SetEquals(todo) != true)
                wanted = new HashSet<string>(todo, todo.Comparer);
            Go();
            return names;
        }
    }

    void Go()
    {
        if (running || faults >= Tries || (game != null && wanted == null))
            return;
        running = true;
        new Thread(Work)
        {
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal,
            Name = "JEI mod names"
        }.Start();
    }

    void Work()
    {
        for (;;)
        {
            HashSet<string>? todo = null;
            try
            {
                if (game == null)
                {
                    var known = vanilla();
                    var ahead = first?.Invoke(known);
                    lock (gate)
                    {
                        game = known;
                        wanted ??= ahead;
                    }

                    Interlocked.Increment(ref version);
                }

                lock (gate)
                {
                    active = todo = wanted;
                    wanted = null;
                    if (todo == null)
                    {
                        running = false;
                        return;
                    }
                }

                var found = find(todo);
                lock (gate)
                {
                    names = found;
                    namedFor = todo;
                    active = null;
                    Interlocked.Increment(ref version);
                }
            }
            catch (Exception error)
            {
                trouble("Mod names: " + error.Message);
                lock (gate)
                {
                    faults++;
                    running = false;
                    active = null;
                    return;
                }
            }
        }
    }
}
