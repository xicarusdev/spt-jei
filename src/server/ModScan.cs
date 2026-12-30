#nullable enable
namespace XicarusJei;

internal sealed class ModScan(Func<HashSet<string>> vanilla, Func<HashSet<string>,Dictionary<string,string>> find, Action<string> trouble, Func<HashSet<string>,HashSet<string>>? first = null)
{
    const int Tries=3;
    readonly object gate=new();
    HashSet<string>? wanted, namedFor, active;
    volatile HashSet<string>? game;
    volatile Dictionary<string,string> names=[];
    bool running;
    int faults;
    long version;

    internal HashSet<string>? Vanilla=>game;
    internal bool Works { get { lock(gate) return running; } }
    internal ulong Version=>(ulong)Interlocked.Read(ref version);

    internal void Start() { lock(gate) Go(); }
    internal IReadOnlyDictionary<string,string> Names(HashSet<string> todo)
    {
        lock(gate)
        {
            if((active ?? namedFor)?.SetEquals(todo)==true) wanted=null;
            else if(wanted?.SetEquals(todo)!=true) wanted=new HashSet<string>(todo,todo.Comparer);
            Go();
            return names;
        }
    }
    void Go()
    {
        if(running || faults>=Tries || (game!=null && wanted==null)) return;
        running=true;
        new Thread(Work) { IsBackground=true, Priority=ThreadPriority.BelowNormal, Name="JEI mod names" }.Start();
    }
    void Work()
    {
        for(;;)
        {
            HashSet<string>? todo=null;
            try
            {
                if(game==null)
                {
                    var known=vanilla(); var ahead=first?.Invoke(known);
                    lock(gate) { game=known; wanted??=ahead; }
                    Interlocked.Increment(ref version);
                }
                lock(gate) { active=todo=wanted; wanted=null; if(todo==null) { running=false; return; } }
                var found=find(todo);
                lock(gate)
                {
                    names=found;
                    namedFor=todo;
                    active=null;
                    Interlocked.Increment(ref version);
                }
            }
            catch(Exception e)
            {
                trouble("Mod names: "+e.Message);
                lock(gate) { faults++; running=false; active=null; return; }
            }
        }
    }
}
