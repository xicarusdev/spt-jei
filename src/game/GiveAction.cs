using System;
using System.Collections;
using EFT.InventoryLogic;

namespace XicarusJei;

sealed class GiveAction : IAction
{
    readonly GiveGame game = new();
    readonly Giving<Item> giving;
    bool reserved;
    long epoch;
    string owner;

    public string Id => "give";

    public bool Takes(Entry e) => e.Kind == "item";
    public string Blocked()
        => !Data.Gives
            ? Data.NoGiving
            : reserved || Trash.Busy ? "One moment" : StashLookup.Attached ? StashGrant.Blocked() : giving.Blocked();
    internal GiveAction()
    {
        giving = new Giving<Item>(game);
        giving.Gate = () => !Controls.Allowed || !Data.Browser.Cheats
            ? "Cheats are off"
            : !Data.Gives ? Data.NoGiving : reserved && epoch != Controls.Epoch ? "Canceled" : null;
    }

    public void Run(Wish w, Action<Outcome> done) => Begin(w, null, done);
    public void Drag(Wish w, Action<Outcome> done) => Drag(w, () => new Hand(w.Placed, w.Copy as Item), done);
    internal void Drag(Wish w, Func<Hand> create, Action<Outcome> done) => Begin(w, create, done);
    void Begin(Wish w, Func<Hand> create, Action<Outcome> done)
    {
        // Reserve now, not on the next Update. A second request must never clobber Hand.current.
        if (Blocked()is { } reason)
        {
            done(new Outcome(false, reason));
            return;
        }

        if (StashLookup.Attached)
        {
            StashGrant.Start(w, create != null, done);
            return;
        }

        owner = game.Owner(out var why);
        if (owner == null)
        {
            done(new Outcome(false, why));
            return;
        }

        reserved = true;
        epoch = Controls.Epoch;
        Hand hand = null;
        try
        {
            hand = create?.Invoke();
            Runner.Start(Hold(w, hand, done));
        }
        catch
        {
            reserved = false;
            hand?.End();
            throw;
        }
    }

    IEnumerator Hold(Wish w, Hand hand, Action<Outcome> done)
    {
        try
        {
            if (epoch != Controls.Epoch || owner != game.Owner(out _) || hand?.Canceled == true)
                yield break;
            var job = hand == null ? giving.Run(w, done) : giving.Drag(w, hand, done);
            try
            {
                while (job.MoveNext())
                    yield return null;
            }
            finally
            {
                (job as IDisposable)?.Dispose();
            }
        }
        finally
        {
            reserved = false;
            owner = null;
            hand?.End();
        }
    }
}
