// The way of a given item from the click into the bags, step by step. What the game does is behind IGiveGame, so that every way
// it can go wrong runs in the tests.
using System;
using System.Collections;
using System.Collections.Generic;

namespace XicarusJei;

public enum Answer
{
    Open,
    Yes,
    No
}

// a place that was found. Go: asks the game to move the item there, from then on only the game knows what becomes of it
public interface IMove
{
    void Go();
    Answer Said { get; }

    string Error { get; }

    // the place is still there while the item waits for its model
    bool There => true;

    // the game asks something itself (how many of the stack), so far there is no hurry
    bool Asks => false;
}

public interface IGiveGame<T>
    where T : class
{
    double Clock { get; }

    // raid, character and inventory as one text. null: not possible, why says it
    string Owner(out string why);
    // throws when it cannot
    T Make(Wish wish);
    // null: whole
    string Wrong(T item);
    // asked again and again. Open: still loading
    Func<Answer> Load(T item);
    // null: no room
    IMove Find(T item);
    bool Ground { get; }

    bool Drop(T item);
    // it is in the inventory now
    bool Has(T item);
    // the templates in it that the character does not know yet
    IReadOnlyList<string> Unknown(T item);
    void Learn(string template);
    // before it goes anywhere: it and all that is in it counts as searched, so no view ever shows it otherwise
    void Search(T item);
    // it is there: its new place is known, shown anew
    void Arrived(T item);
    void Log(string line, Exception e = null);
}

public sealed class Giving<T>
    where T : class
{
    public const double LoadTime = 60, MoveTime = 10;
    readonly IGiveGame<T> game;
    public Giving(IGiveGame<T> game) => this.game = game;
    // the one gate that all giving goes through, whatever began it. Null: open, else why not. Closed while something hangs on
    // the pointer: that is gone too
    public Func<string> Gate = () => null;
    // null: nothing is under way. Until it is clear what became of one item, there is no next one
    public string Busy { get; private set; }

    public string Blocked()
    {
        var shut = Gate();
        if (shut != null)
            return shut;
        game.Owner(out var why);
        return why ?? Busy;
    }

    // what every way of giving needs: one voice, one eye on the owner, and nothing that can throw past it
    sealed class Job
    {
        readonly Giving<T> g;
        readonly Wish wish;
        readonly string id, name;
        readonly Action<Outcome> done;
        public T Item;
        public string Who, Bad;
        Func<Answer> load;
        double end;
        string fault;
        public Job(Giving<T> g, Wish wish, Action<Outcome> done)
        {
            this.g = g;
            this.wish = wish;
            id = wish.Id;
            name = wish.Name;
            this.done = done;
        }

        public void Say(bool ok, string text)
        {
            g.game.Log($"give {id} {name}: {(ok ? "given" : text)}");
            Safe(() => done(new Outcome(ok, text)));
        }

        // only the log hears of it
        public void Quiet(string why) => g.game.Log($"give {id} {name}: {why}");
        public bool Safe(Action a)
        {
            try
            {
                a();
                return true;
            }
            catch (Exception error)
            {
                Bad = Reading.Short(error);
                try
                {
                    g.game.Log($"give {id}", error);
                }
                catch
                {
                }

                return false;
            }
        }

        public bool Same()
        {
            var ok = false;
            Safe(() => ok = g.game.Owner(out _)is { } now && now == Who);
            return ok;
        }

        public bool Shut(out string why)
        {
            string w = null;
            if (!Safe(() => w = g.Gate()))
                w = Bad;
            why = w;
            return w != null;
        }

        public bool Has()
        {
            var ok = false;
            Safe(() => ok = g.game.Has(Item));
            return ok;
        }

        // only now, when it is really there, and only what the character does not know yet
        public void There()
        {
            if (!Same())
                return;
            Safe(() =>
            {
                foreach (var text in new HashSet<string>(g.game.Unknown(Item)))
                    g.game.Learn(text);
            });
            Safe(() => g.game.Arrived(Item));
        }

        // false: it is said already why not
        public bool Begin()
        {
            if (Shut(out var why))
            {
                Say(false, why);
                return false;
            }

            Safe(() => Who = g.game.Owner(out why));
            if (Who == null)
            {
                Say(false, why ?? Reasons.Not(null));
                return false;
            }

            if (Safe(() =>
            {
                Item = g.game.Make(wish);
                Bad = g.game.Wrong(Item);
                if (Bad == null)
                    load = g.game.Load(Item);
            }) && Bad == null)
            {
                Patience();
                return true;
            }

            Say(false, Reasons.Not(Bad));
            return false;
        }

        // counts the time for the model from now
        public void Patience() => end = g.game.Clock + LoadTime;
        public Answer Loaded()
        {
            var a = Answer.Open;
            if (!Safe(() => a = load()))
            {
                fault ??= Bad;
                a = Answer.No;
            }

            if (a == Answer.No)
                fault ??= "Loading failed";
            else if (a == Answer.Open && g.game.Clock >= end)
            {
                fault = $"Not loaded after {LoadTime:0} s";
                a = Answer.No;
            }

            return a;
        }

        public void NoModel() => Say(false, "Not added. The model did not load. " + fault);
        // loaded: is everything still as at the start?
        public bool Still()
        {
            if (Shut(out var why))
            {
                Say(false, why);
                return false;
            }

            if (!Same())
            {
                Say(false, "Not added. The raid or character changed");
                return false;
            }

            Bad = null;
            Safe(() => Bad = g.game.Wrong(Item));
            if (Bad == null)
                return true;
            Say(false, Reasons.Not(Bad));
            return false;
        }
    }

    public IEnumerator Run(Wish wish, Action<Outcome> done)
    {
        var name = wish.Name;
        Busy = "One moment";
        var j = new Job(this, wish, done);
        if (!j.Begin())
        {
            Busy = null;
            yield break;
        }

        Answer loaded;
        while ((loaded = j.Loaded()) == Answer.Open)
            yield return null;
        if (loaded != Answer.Yes)
        {
            j.NoModel();
            Busy = null;
            yield break;
        }

        if (!j.Still())
        {
            Busy = null;
            yield break;
        }

        IMove move = null;
        if (!j.Safe(() => move = game.Find(j.Item)))
        {
            j.Say(false, Reasons.Not(j.Bad));
            Busy = null;
            yield break;
        }

        if (move == null)
        {
            if (wish.Quick || !game.Ground)
            {
                j.Say(false, wish.Equip ? "No free equipment slot" : "No room");
                Busy = null;
                yield break;
            }

            j.Safe(() => game.Search(j.Item));
            var lies = false;
            var clear = j.Safe(() => lies = game.Drop(j.Item));
            if (lies)
            {
                j.There();
                j.Say(true, name + " ↓");
            }
            else
                j.Say(false, clear ? "Not added. No room" : "Not sure where the item is. Check the ground");
            Busy = null;
            yield break;
        }

        var end = Finish(j, move, name);
        while (end.MoveNext())
            yield return null;
    }

    // held on the pointer and let go somewhere. The item is only a picture until the game has taken it: whatever ends the drag
    // before that leaves nothing behind
    public IEnumerator Drag(Wish wish, IHand<T> hand, Action<Outcome> done)
    {
        Busy = "One moment";
        var j = new Job(this, wish, done);
        bool released = false;
        try
        {
            if (!j.Begin())
                yield break;
            if (!j.Safe(() => hand.Lift(j.Item)))
            {
                j.Say(false, Reasons.Not(j.Bad));
                yield break;
            }

            Held State()
            {
                var state = Held.Gone;
                j.Safe(() => state = hand.Now);
                return state;
            }

            Held now;
            while ((now = State()) == Held.Yes)
            {
                if (j.Shut(out _))
                {
                    j.Quiet("drag ended, the gate is shut");
                    yield break;
                }

                if (!j.Same())
                {
                    j.Quiet("drag ended, not the same raid or character any more");
                    yield break;
                }

                j.Loaded();
                if (!j.Safe(hand.Follow))
                {
                    j.Say(false, Reasons.Not(j.Bad));
                    yield break;
                }

                yield return null;
            }

            IMove move = null;
            if (now == Held.Gone || !j.Safe(() => move = hand.Drop(j.Item)) || move == null)
            {
                j.Quiet(now == Held.Gone ? "drag canceled" : "let go where nothing takes it");
                yield break;
            }

            // Loading may span many frames. Recheck the same target before and after the wait.
            j.Patience();
            for (;;)
            {
                var loaded = j.Loaded();
                var there = false;
                if (!j.Safe(() => there = move.There) || !there || State() == Held.Gone || !j.Same() || j.Shut(out _))
                {
                    j.Quiet("canceled while the model loaded, "
                        + (j.Shut(out _)
                            ? "the gate is shut"
                            : !j.Same()
                                ? "not the same raid or character any more"
                                : State() == Held.Gone
                                    ? "the inventory was closed or the drag ended"
                                    : "the place is not the same any more"));
                    yield break;
                }

                if (loaded == Answer.Yes)
                    break;
                if (loaded != Answer.Open)
                {
                    j.NoModel();
                    yield break;
                }

                yield return null;
            }

            if (!j.Still())
                yield break;
            released = true;
            if (!j.Safe(hand.Away))
            {
                j.Say(false, "Could not drop it there. Nothing was added");
                yield break;
            }

            var end = Finish(j, move, wish.Name, true);
            while (end.MoveNext())
                yield return null;
        }
        finally
        {
            // Disposing a suspended job must release the reservation as well as the preview.
            try
            {
                if (!released)
                    j.Safe(hand.Away);
            }
            finally
            {
                Busy = null;
            }
        }
    }

    // from here on it may be there, whatever is said about it: never a second one until that is clear
    IEnumerator Finish(Job j, IMove move, string name, bool dragged = false)
    {
        j.Safe(() => game.Search(j.Item));
        var gone = j.Safe(move.Go);
        var end = game.Clock + MoveTime;
        var told = false;
        while (true)
        {
            if (dragged && !j.Same())
            {
                j.Quiet("drag confirmation belongs to a previous raid or character");
                break;
            }

            var said = Answer.Open;
            j.Safe(() =>
            {
                said = move.Said;
                if (move.Asks)
                    end = game.Clock + MoveTime;
            });
            // Native drags can expose an item temporarily before the task rejects or reverts it.
            // The non-drag transaction path still uses inventory evidence if its callback was lost.
            if (said == Answer.Yes || !dragged && (said == Answer.No || !gone || told || game.Clock >= end) && j.Has())
            {
                j.There();
                j.Say(true, name);
                break;
            }

            if (said == Answer.No)
            {
                string e = null;
                j.Safe(() => e = move.Error);
                if (dragged && e == null)
                    j.Quiet("the place does not take it");
                else
                    j.Say(false, Reasons.Not(e));
                break;
            }

            if (told && !j.Same())
            {
                j.Quiet("the raid ended before it was clear");
                break;
            }

            if (!told && (!gone || game.Clock >= end))
            {
                told = true;
                Busy = "Still checking the last item";
                j.Say(false, "Not sure if you got the item. Wait before adding more");
            }

            yield return null;
        }

        Busy = null;
    }
}

// what the pointer does with the item it holds
public enum Held
{
    Yes,
    Dropped,
    Gone
}

public interface IHand<in T>
{
    Held Now { get; }

    // it hangs on the pointer from now on
    void Lift(T item);
    // every frame while it is held: the picture follows, the place below lights up
    void Follow();
    // let go here. Null: nothing here takes it. Remembers the place, does nothing yet
    IMove Drop(T item);
    // the picture goes. Can be called at any time and more than once
    void Away();
}

// press, hold and move is a drag, press and let go is a click. A hand that shakes a little still clicks
public sealed class Grip
{
    public const float Far = 9; // units, a seventh of a cell
    Zone at;
    float x, y;
    public bool Down => at != null;

    public void Press(Zone z, float px, float py)
    {
        at = z;
        x = px;
        y = py;
    }

    public void Forget() => at = null;
    // null: not (yet) a drag. Else what is dragged, once
    public Zone Move(float px, float py)
    {
        if (at?.Entry == null || (px - x) * (px - x) + (py - y) * (py - y) < Far * Far)
            return null;
        var z = at;
        at = null;
        return z;
    }

    // let go without having gone far: what was clicked
    public Zone Release()
    {
        var z = at;
        at = null;
        return z;
    }
}
