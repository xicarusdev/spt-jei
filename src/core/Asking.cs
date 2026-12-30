using System;
using System.Threading.Tasks;

namespace XicarusJei;

public sealed class Asking : Asking<Links> { public Asking(Func<string, Task<string>> send, Func<double> clock) : base(send, clock, Links.Read, l => l.Data.Stamp) { } }

public class Asking<T> where T : class
{
    public const int Tries = 3; public const double Pause = 20, Patience = 60;
    readonly Func<string, Task<string>> send; readonly Func<double> clock; readonly Func<string, bool, T> read; readonly Func<T, string> stamp;
    Task<T> asked; double next, end, begun = -1; int tries; bool wanted;
    public Asking(Func<string, Task<string>> send, Func<double> clock, Func<string, bool, T> read, Func<T, string> stamp) { this.send = send; this.clock = clock; this.read = read; this.stamp = stamp; }
    public T Good { get; private set; }
    public string Trouble { get; private set; }
    public bool Settled => !wanted && asked == null;

    public bool Hopes(double seconds) => Good == null && Trouble == null && !Settled && (begun < 0 || clock() - begun < seconds);

    public void Want() { if (begun < 0) begun = clock(); wanted = true; tries = 0; next = 0; }
    public bool Tick()
    {
        if (asked == null)
        {
            if (!wanted || clock() < next) return false; wanted = false; tries++; end = clock() + Patience; var have = Good == null ? null : stamp(Good);
            try { asked = send(have).ContinueWith(a => read(a.Result, have != null), TaskScheduler.Default); } catch (Exception e) { asked = Task.FromException<T>(e); }
        }
        if (!asked.IsCompleted && clock() < end) return false;
        var a = asked; asked = null;
        if (a.Status == TaskStatus.RanToCompletion) { Trouble = null; if (a.Result == null) return false; Good = a.Result; return true; }
        Trouble = a.IsFaulted ? a.Exception.GetBaseException().Message : a.IsCanceled ? "canceled" : "no answer"; if (!a.IsCompleted) a.ContinueWith(x => x.Exception, TaskScheduler.Default);
        if (wanted) return false; if (tries < Tries) { wanted = true; next = clock() + Pause; } return false;
    }
}
