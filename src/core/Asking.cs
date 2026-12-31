// Asks the server part for something (links, prices), again when the data may be new, and keeps the last good answer when
// something fails.
using System;
using System.Threading.Tasks;

namespace XicarusJei;

// asks for the links
public sealed class Asking : Asking<Links>
{
    public Asking(Func<string, Task<string>> send, Func<double> clock) : base(send, clock, Links.Read, l => l.Data.Stamp)
    {
    }
}

// read: the answer and whether there was something before, null: that is still right. stamp: names what is there
public class Asking<T>
    where T : class
{
    public const int Tries = 3;
    public const double Pause = 20, Patience = 60;
    readonly Func<string, Task<string>> send;
    readonly Func<double> clock;
    readonly Func<string, bool, T> read;
    readonly Func<T, string> stamp;
    Task<T> asked;
    double next, end, begun = -1;
    int tries;
    bool wanted;
    // send: the stamp of what is there already goes with it
    public Asking(Func<string, Task<string>> send, Func<double> clock, Func<string, bool, T> read, Func<T, string> stamp)
    {
        this.send = send;
        this.clock = clock;
        this.read = read;
        this.stamp = stamp;
    }

    public T Good { get; private set; }
    public string Trouble { get; private set; }
    // nothing more will come until it is wanted again
    public bool Settled => !wanted && asked == null;

    // nothing has come yet and it is still worth waiting for: no fault so far, and not longer than this
    public bool Hopes(double seconds) => Good == null && Trouble == null && !Settled && (begun < 0 || clock() - begun < seconds);

    public void Want()
    {
        if (begun < 0)
            begun = clock();
        wanted = true;
        tries = 0;
        next = 0;
    }

    // true: new links are there
    public bool Tick()
    {
        if (asked == null)
        {
            if (!wanted || clock() < next)
                return false;
            wanted = false;
            tries++;
            end = clock() + Patience;
            var have = Good == null ? null : stamp(Good);
            try
            {
                asked = send(have).ContinueWith(a => read(a.Result, have != null), TaskScheduler.Default);
            }
            catch (Exception error)
            {
                asked = Task.FromException<T>(error);
            }
        }

        if (!asked.IsCompleted && clock() < end)
            return false;
        var task = asked;
        asked = null;
        if (task.Status == TaskStatus.RanToCompletion)
        {
            Trouble = null;
            if (task.Result == null)
                return false;
            Good = task.Result;
            return true;
        }

        // failed, canceled or no answer at all: the last good one stays
        Trouble = task.IsFaulted ? task.Exception.GetBaseException().Message : task.IsCanceled ? "canceled" : "no answer";
        if (!task.IsCompleted)
            task.ContinueWith(x => x.Exception, TaskScheduler.Default);
        if (wanted)
            return false;
        if (tries < Tries)
        {
            wanted = true;
            next = clock() + Pause;
        }

        return false;
    }
}
