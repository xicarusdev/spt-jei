#nullable disable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using SPTushonka.Common.Http;
using UnityEngine;

namespace XicarusJei;

// Nothing is created, inserted or deleted here. The ordinary profile updater consumes the server's
// ItemEventRouterResponse. The independent receipt lets us distinguish a queued action,
// an inventory warning, and a change actually visible in the same client's stash.
// That updater (ProfileUpdatesHandler.ManageNewItems) knows the stash and the worn slots as parents. A bag, a rig, the
// pockets or a case in the stash is none of them: it throws, and the item would be on the server only. So what is meant for
// one of those is given into the stash and goes on from there with the game's own move, which tells the server itself.
// At the end both are asked where the item is. When they do not agree, the server takes it back in both.
internal static class StashGrant
{
    sealed class Operation
    {
        internal ItemsPanel Host;
        internal ClientBackendSession Session;
        internal IntPtr Stash, Controller;
        internal string Profile, CopyId;
        internal CopyOrigin Origin;
        internal int Version;
        internal long Epoch;
        internal Wish Wish;
        internal Entry Entry;
        internal Action<Outcome> Done;
        internal int Count, Frame;
        internal Item Preview;
        internal BuildLease Lease;
        internal StashTicket.Destination Place;
        internal InventoryController Hands;
        internal bool Deep, Moved, Agreed, Undone, Reversed;
        // Ctrl: the gear first, else the stash. What was meant for a bag and does not get there stays where the server has put it
        internal bool Stays => Deep && Wish.Quick;

        // the item is here and on the server, but not every part of it is seen here
        internal bool Partial;
        internal double WholeBy;
        internal string Named(string where)
            => where
                + " · "
                + Entry.Short
                + (Count > 1 ? " ×" + Count : "")
                + (Partial ? " · restart the game to see all parts" : "");
        internal int Faults;
        internal Dictionary<string, int> Before;
        internal double SentAt;
        internal bool Rotate, Carry, Sent, Finished;
        internal StashTicket Ticket;
        internal StashTicket.Row? Find(string id)
        {
            if (!SameProfile())
                return null;
            var bag = Session.Profile.Inventory;
            var found = StashPointer.Locate(bag, id);
            if (found == null)
                return null;
            if (StashPointer.Address(bag, found.CurrentAddress)is { } pos)
                return new(
                    found.Id,
                    found.TemplateId.ToString(),
                    found.StackObjectsCount,
                    pos.Parent,
                    pos.Slot,
                    pos.X,
                    pos.Y,
                    pos.Rotate);
            var box = found.CurrentAddress?.Container; // the player has put it into something else
            return new(found.Id, found.TemplateId.ToString(), found.StackObjectsCount, box?.ParentItem?.Id, box?.ID);
        }

        internal bool Complete(StashTicket.Receipt r)
        {
            if (r.Parts is not { Length: > 0 })
                return true;
            if (!SameProfile())
                return false;
            try
            {
                var root = StashPointer.Locate(Session.Profile.Inventory, r.Rows[0].Id);
                return root != null
                    && StashTicket.Complete(
                        r,
                        GiveGame.Parts(root).Skip(1).Select(p => new StashTicket.Part(
                            p.Id,
                            p.TemplateId.ToString(),
                            p.StackObjectsCount)));
            }
            catch (Exception)
            {
                return false;
            } // retry a half-applied native update until the deadline
        }

        // A moment for the parts to come. After that it counts as arrived all the same: it is on the server as a whole,
        // and a difference in a list of parts is no reason to take a gift away again
        internal bool Whole(StashTicket.Receipt r)
        {
            if (Partial || Complete(r))
                return true;
            if (WholeBy == 0)
                WholeBy = Now + 3;
            if (Now < WholeBy)
                return false;
            Partial = true;
            Plugin.L.LogWarning($"give {Wish.Id}: {r.Parts.Length} parts on the server, not the same here. Kept");
            return true;
        }

        internal bool SameProfile()
        {
            var current = Current;
            return current != null
                && current.Pointer == Session.Pointer
                && current.Profile?.Id == Profile
                && current.Profile.Inventory?.Stash?.Pointer == Stash
                && current._profileUpdaters?.ContainsKey(Profile) == true;
        }

        internal bool Usable()
            => this == active
                && !Finished
                && Epoch == Controls.Epoch
                && Version == StashLookup.Version
                && Controls.StashAllowed
                && !Controls.ConsoleOpen
                && !Controls.SettingsOpen
                && Application.isFocused
                && StashLookup.Valid()
                && Host != null
                && Host == StashLookup.Host
                && Host._inventoryController?.Pointer == Controller
                && SameProfile()
                && Host._session?.TryCast<ClientBackendSession>()?.Pointer == Session.Pointer
                && Host._profile?.Id == Profile
                && Host._inventoryController.Inventory?.Stash?.Pointer == Stash
                && Host._simpleStashPanel?._item?.Pointer == Stash;
        internal bool Owned(Item source)
        {
            if (source == null
                || source.CurrentAddress == null
                || source.QuestItem
                || source.Id != CopyId
                || source.TemplateId.ToString() != Wish.Id)
                return false;
            var inventory = Session.Profile.Inventory;
            return inventory.Stash.TryFindItem(CopyId, out var item) && item?.Pointer == source.Pointer
                || inventory.Equipment != null
                    && inventory.Equipment.TryFindItem(CopyId, out var itemE)
                    && itemE?.Pointer == source.Pointer;
        }

        internal bool Allowed()
            => Usable()
                && Permit(Wish.Id)
                && (Wish.BuildId == null || PresetLibrary.StillCurrent(Wish))
                && (string.IsNullOrEmpty(Wish.Round) || Permit(Wish.Round))
                && (CopyId == null || Owned(Wish.Copy as Item));
        internal void End(bool ok, string reason)
        {
            if (Finished)
                return;
            Finished = true;
            var lease = Lease;
            Lease = null;
            try
            {
                lease?.Dispose();
            }
            catch (Exception error)
            {
                Runner.Trouble("release build models", error);
            }

            if (this == active)
            {
                StashPointer.InTransit = null;
                active = null;
                if (Carry)
                    Restore();
                Preview = null;
            }

            if (!string.IsNullOrEmpty(reason))
                Done?.Invoke(new Outcome(ok, reason));
        }

        internal void Restore()
        {
            Carry = false;
            try
            {
                StashPointer.Clear();
            }
            finally
            {
                StashLookup.Recover(Version);
            }
        }
    }

    static Operation active;
    static int left = -1, right = -1, escape = -1, consumed = -1;
    static ClientBackendSession Current
        => SPTushonka.Reflection.Utils.PatchConstants.BackEndSession?.TryCast<ClientBackendSession>();
    internal static bool Carrying => active?.Carry == true;
    internal static bool UsedButton => Time.frameCount == consumed;

    static bool Permit(string id)
        => StashTicket.Id(id)
            && !Data.Broken(id)
            && Singleton<ItemFactory>.Instantiated
            && Singleton<ItemFactory>.Instance.ItemTemplates.TryGetValue(new MongoID(id), out var itemTemplate)
            && itemTemplate != null
            && !itemTemplate.QuestItem;
    internal static string Blocked()
    {
        if (!Controls.StashAllowed)
            return "Cheats are off";
        if (!Data.Gives)
            return Data.NoGiving;
        if (active != null)
            return StashTicket.Pending;
        if (Hand.Pending || !StashLookup.Valid() || Controls.ConsoleOpen || Controls.SettingsOpen || !Application.isFocused)
            return "Open your stash";
        return null;
    }

    internal static bool OnPanel(ItemView view)
    {
        if (!StashLookup.Attached || !StashLookup.Valid() || view == null || view.Item is not { } item)
            return false;
        // An open backpack window lives outside ItemsPanel. Verify the instance in our own inventory.
        var panel = view.GetComponentInParent<ItemsPanel>();
        if (panel != null && panel != StashLookup.Host)
            return false;
        var inventory = StashLookup.Host._inventoryController?.Inventory;
        return StashPointer.Locate(inventory, item.Id)?.Pointer == item.Pointer;
    }

    internal static void Start(Wish wish, bool place, Action<Outcome> done)
    {
        void No(string x) => done?.Invoke(new Outcome(false, x));
        Operation operation = null;
        try
        {
            if (Blocked()is { } why)
            {
                No(why);
                return;
            }

            var item = wish?.BuildId == null ? Data.Browser.Catalog.Item(wish?.Id) : PresetLibrary.Match(wish);
            if (item == null || item.Id != wish?.Id || item.Kind != "item" || item.Broken || !Permit(item.Id))
            {
                No("Lookup only");
                return;
            }

            var panel = StashLookup.Host;
            var session = Current;
            if (session?.Profile?.Inventory?.Stash == null || panel?._inventoryController == null)
            {
                No("Stash not ready");
                return;
            }

            var source = wish.Copy as Item;
            if (wish.Copy != null && source == null)
            {
                No("Original no longer available");
                return;
            }

            operation = new Operation
            {
                Host = panel,
                Session = session,
                Profile = session.Profile.Id,
                Stash = session.Profile.Inventory.Stash.Pointer,
                Controller = panel._inventoryController.Pointer,
                Hands = panel._inventoryController,
                Version = StashLookup.Version,
                Epoch = Controls.Epoch,
                CopyId = source?.Id,
                Entry = item,
                Wish = wish,
                Done = done,
                Frame = Time.frameCount
            };
            active = operation;
            if (!operation.Allowed())
            {
                operation.End(false, "Stash or item unavailable");
                return;
            }

            var itemTemplate = Singleton<ItemFactory>.Instance.ItemTemplates[new MongoID(item.Id)];
            int max = itemTemplate.StackMaxSize;
            if (wish.Quick && max > 1)
            {
                wish.Count = 0;
                wish.Round = null;
                wish.Many = true;
            }

            operation.Count = max <= 1
                ? 1
                : source != null
                    ? max
                    : wish.Count > 0 ? wish.Count : (wish.Many || itemTemplate.TryCast<AmmoTemplate>() != null) ? max : 1;
            if (max < 1 || operation.Count < 1 || operation.Count > max)
            {
                operation.End(false, "Invalid stack amount");
                return;
            }

            if (!place && !wish.Quick && wish.BuildId == null)
            {
                Send(operation, default);
                return;
            }

            // GiveGame owns only a detached clone. The only inventory mutation is the server event.
            operation.Origin = ItemCopy.Origin(source);
            operation.Preview = new GiveGame().Make(wish);
            if (operation.Preview == null
                || operation.Preview.TemplateId.ToString() != wish.Id
                || operation.Preview.StackObjectsCount != operation.Count
                || operation.Preview.QuestItem)
            {
                operation.End(false, "Cannot preview this selection");
                return;
            }

            if (!place && !wish.Quick)
            {
                Send(operation, default);
                return;
            }

            if (wish.Quick)
            {
                var target = StashPointer.Quick(panel._inventoryController, operation.Preview, wish.Equip);
                if (!target.HasValue && wish.Equip)
                {
                    operation.End(false, "No free equipment slot");
                    return;
                }

                // Only Ctrl-click may fall back to the server's main-stash allocator.
                Send(operation, target ?? default);
                return;
            }

            operation.Carry = true;
            Panel.ForgetGrip();
            Data.Browser.CloseMenu();
            StashLookup.Reveal();
            StashPointer.Begin(operation.Preview);
            StashPointer.Follow(panel, operation.Preview, false, operation.Origin);
        }
        catch (Exception error)
        {
            Runner.Trouble("stash select", error);
            if (operation == null)
                No("Cannot select this item");
            else
                operation.End(false, operation.Sent ? StashTicket.Uncertain : "Cannot select this item");
        }
    }

    // Consume placement clicks before or after the native ItemView.Update pass.
    static void Use(int button)
    {
        consumed = Time.frameCount;
        if (button == 0)
            left = consumed;
        else if (button == 1)
            right = consumed;
    }

    internal static bool Owns(int button)
    {
        if (!StashLookup.Attached || button < 0 || button > 1)
            return false;
        if (Carrying && (Input.GetMouseButtonDown(button) || Input.GetMouseButtonUp(button)))
            Use(button);
        var at = button == 0 ? left : right;
        return at >= 0
            && (at == Time.frameCount
                || !Input.GetMouseButtonDown(button) && (Input.GetMouseButton(button) || Input.GetMouseButtonUp(button)));
    }

    internal static bool Escape()
    {
        if (escape == Time.frameCount)
            return true;
        if (!Carrying)
            return false;
        escape = Time.frameCount;
        Cancel();
        return true;
    }

    internal static void Cancel()
    {
        // A dispatched action may still arrive. Never resend it or synthesize a local rollback.
        if (active is { Sent: false } operation)
            operation.End(false, null);
    }

    internal static void Tick()
    {
        if (left >= 0 && !Input.GetMouseButton(0) && !Input.GetMouseButtonUp(0))
            left = -1;
        if (right >= 0 && !Input.GetMouseButton(1) && !Input.GetMouseButtonUp(1))
            right = -1;
        if (active is not { Carry: true } operation)
            return;
        try
        {
            if (!operation.Usable())
            {
                Cancel();
                return;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                Escape();
                return;
            }

            if (Input.GetMouseButtonDown(1))
            {
                Use(1);
                Cancel();
                return;
            }

            if (Input.GetKeyDown(KeyCode.R))
                operation.Rotate = !operation.Rotate;
            var aimed = StashPointer.Follow(operation.Host, operation.Preview, operation.Rotate, operation.Origin);
            if (operation.Frame == Time.frameCount)
                return;
            if (operation.Wish.Placed ? !Input.GetMouseButtonDown(0) : Input.GetMouseButton(0))
                return;
            if (!operation.Wish.Placed && !Input.GetMouseButtonUp(0))
            {
                Cancel();
                return;
            }

            Use(0);
            if (aimed is not { } hit || !hit.Valid || !hit.Exact || operation.Origin?.Conflicts(hit.Parent, hit.Merge) == true)
            {
                operation.End(false, null);
                return;
            }

            operation.Restore();
            Send(operation, hit);
        }
        catch (Exception error)
        {
            Runner.Trouble("stash cursor", error);
            operation.End(false, operation.Sent ? StashTicket.Uncertain : "Placement canceled");
        }
    }

    static void Send(Operation op, StashTicket.Destination place)
    {
        op.Place = place;
        op.Deep = StashPointer.Deep(op.Session.Profile.Inventory, place);
        op.Ticket = new StashTicket(op.Wish, op.CopyId, op.Stays ? default : place, op.Deep);
        Runner.Start(Safe(op));
    }

    static IEnumerator Safe(Operation op)
    {
        var flow = Exchange(op);
        while (!op.Finished)
        {
            bool more;
            try
            {
                more = flow.MoveNext();
            }
            catch (Exception e)
            {
                StashPointer.InTransit = null;
                Runner.Trouble("inventory request", e);
                if (!op.Sent)
                {
                    op.End(false, "Inventory unavailable");
                    yield break;
                }

                if (++op.Faults > 3)
                {
                    op.End(false, StashTicket.Uncertain);
                    yield break;
                }

                // A native exception after enqueue says nothing about server execution.
                // Recovery may look up or settle the old token. It cannot resend a give.
                more = true;
                flow = Recover(op);
            }

            if (!more)
                break;
            yield return null;
        }
    }

    static double Now => Time.realtimeSinceStartupAsDouble;

    static bool ClearQueue(ClientBackendSession s)
        => !s.IsFlushing
            && s.QueueStatus == EOperationQueueStatus.Idle
            && s._waitingOperation == null
            && s._incomingOperations?.Count == 0
            && s._unsentCommands?.Count == 0;

    static Task<string> Query(string body, string route = StashTicket.Route)
    {
        var read = RequestHandler.PostJsonAsync(route, body);
        _ = read.ContinueWith(t =>
        {
            _ = t.Exception;
        }, default, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        return read;
    }

    static IEnumerator Exchange(Operation op)
    {
        if (!op.Allowed())
        {
            op.End(false, "Stash changed");
            yield break;
        }

        // A lookup-only server does not understand XicarusJeiGive. Probe before touching its moving route.
        var ping = Query("{}");
        var until = Now + 10;
        while (!ping.IsCompleted && !op.Finished && Now < until)
            yield return null;
        if (op.Finished)
            yield break;
        if (!ping.IsCompletedSuccessfully || !op.Ticket.Connect(ping.Result))
        {
            op.End(false, op.Ticket.GivingDisabled ? Data.NoGiving : StashTicket.Unsupported);
            yield break;
        }

        if (op.Wish.BuildId != null)
        {
            if (!op.Usable())
            {
                op.End(false, "Stash changed");
                yield break;
            }

            // Retain the actual models including the selected ammunition until confirmation.
            op.Lease = new BuildLease(GiveGame.Parts(op.Preview).Select(p => p.Template));
            until = Now + 18;
            while (op.Usable() && !op.Lease.Ready() && Now < until)
                yield return null;
            if (op.Finished)
                yield break;
            if (!op.Usable() || !op.Lease.Ready())
            {
                op.End(false, "Build models unavailable");
                yield break;
            }
        }

        var session = op.Session;
        until = Now + 6;
        // The game sends a move of the player up to a minute later. The give wants a turn of its own, so that goes first.
        if (op.Usable() && !ClearQueue(session))
            session.FlushOperationQueue();
        while (op.Usable() && !ClearQueue(session) && Now < until)
            yield return null;
        if (!op.Allowed())
        {
            op.End(false, "Stash changed");
            yield break;
        }

        if (!ClearQueue(session))
        {
            op.End(false, "Finish your inventory move first");
            yield break;
        }

        op.Before = new(StringComparer.OrdinalIgnoreCase);
        if (op.Place.Merge is { } merge)
        {
            if (op.Find(merge)is not { } row
                || row.Tpl != op.Ticket.Template
                || !op.Place.At(row)
                || row.Count != op.Place.MergeCount)
            {
                op.End(false, "Stack changed · nothing added");
                yield break;
            }

            op.Before.Add(merge, row.Count);
        }

        if (!op.Place.Exact)
        {
            foreach (var it in session.Profile.Inventory.Stash.Grids[0].Items)
                if (it != null && it.TemplateId.ToString() == op.Ticket.Template)
                    op.Before.Add(it.Id, it.StackObjectsCount);
        }

        var action = Newtonsoft.Json.Linq.JObject.Parse(op.Ticket.Body);
        action["epoch"] = op.Ticket.Epoch;
        var early = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Comfort.Common.Callback ack = (Action<Comfort.Common.IResult>)(r => early.TrySetResult(r == null || r.Succeed));
        op.SentAt = Now;
        op.Sent = true;
        session.SendOperationQueued(action, ack);
        var flush = session.FlushOperationQueue();
        until = Now + 1.5;
        while (!flush.IsCompleted && !early.Task.IsCompleted && Now < until)
            yield return null;
        // Even a faulted flush might have reached the server. Resolve by token only.
        var verify = Resolve(op);
        while (verify.MoveNext())
            yield return null;
    }

    // What was given is known, as in a raid. The server has written the same into the profile.
    static void Learn(Operation op, StashTicket.Receipt reply)
    {
        var profile = op.Session.Profile;
        foreach (var row in reply.Rows)
            if (StashPointer.Locate(profile.Inventory, row.Id)is { } item)
                foreach (var part in GiveGame.Parts(item))
                    if (!profile.Examined(part.TemplateId))
                        profile.LearnInEncyclopedia(part.TemplateId);
    }

    static string[] Related(Operation op, StashTicket.Row row) => op.Place.Merge is { } stack ? new[]
    {
        row.Id,
        stack
    }

    : new[]
    {
        row.Id
    };

    // The server has checked the exact destination. Ask the game again after the
    // normal profile update. A lost callback must not cause a second move.
    static IEnumerator MoveOn(Operation op, StashTicket.Receipt receipt)
    {
        var row = receipt.Rows[0];
        var ids = Related(op, row);
        if (!op.Moved && !op.Undone && op.Allowed() && ClearQueue(op.Session) && op.Find(row.Id) == row)
        {
            op.Moved = true;
            var item = StashPointer.Locate(op.Session.Profile.Inventory, row.Id);
            if (item != null)
            {
                StashPointer.InTransit = item;
                try
                {
                    var plan = StashPointer.Step(op.Hands, item, op.Place);
                    if (plan != null
                        && op.Hands.CanExecute(plan)
                        && op.Allowed()
                        && ClearQueue(op.Session)
                        && op.Find(row.Id) == row)
                    {
                        bool? done = null;
                        op.Hands.RunNetworkTransaction(
                            plan,
                            (Comfort.Common.Callback)(Action<Comfort.Common.IResult>)(r => done = r == null || r.Succeed));
                        var until = Now + 6;
                        while (done == null && Now < until && op.SameProfile())
                            yield return null;
                    }
                }
                finally
                {
                    StashPointer.InTransit = null;
                }
            }
        }

        var agree = Agree(op, ids);
        while (agree.MoveNext())
            yield return null;
        if (op.Agreed && Report(op, receipt))
            yield break;
        var undo = Undo(op, ids, receipt);
        while (undo.MoveNext())
            yield return null;
    }

    // True if a final outcome is known. An unchanged staging row requires reversal.
    static bool Report(Operation op, StashTicket.Receipt receipt)
    {
        var status = StashTicket.CheckDestination(receipt.Rows[0], op.Place, op.Find);
        switch (status)
        {
            case StashTicket.Result.Delivered:
            case StashTicket.Result.Temporary when op.Stays:
                try
                {
                    Learn(op, receipt);
                }
                catch (Exception error)
                {
                    Runner.Trouble("known", error);
                }

                op.End(
                    true,
                    op.Named(status == StashTicket.Result.Temporary
                        ? "Added to stash"
                        : op.Place.X.HasValue ? "Added" : "Equipped"));
                return true;
            case StashTicket.Result.Missing:
                op.End(false, "Placement canceled · nothing added");
                return true;
            case StashTicket.Result.Changed:
                // A later player move is not a failed grant. Never erase such an item.
                op.End(false, "Inventory changed · placement unconfirmed");
                return true;
            default:
                return false;
        }
    }

    // Everything the client has done is sent, then both say where these items are.
    static IEnumerator Agree(Operation op, string[] ids)
    {
        op.Agreed = op.Reversed = false;
        for (int i = 0; i < 4 && op.SameProfile(); i++)
        {
            var until = Now + 6;
            if (!ClearQueue(op.Session))
                op.Session.FlushOperationQueue();
            while (!ClearQueue(op.Session) && Now < until && op.SameProfile())
                yield return null;
            if (op.SameProfile() && ClearQueue(op.Session))
            {
                var answer = Query(op.Ticket.LookQuery(ids));
                until = Now + 5;
                while (!answer.IsCompleted && Now < until && op.SameProfile())
                    yield return null;
                if (answer.IsCompletedSuccessfully
                    && op.SameProfile()
                    && op.Ticket.Seen(answer.Result, out var there)
                    && StashTicket.Same(ids, there, op.Find))
                {
                    op.Agreed = true;
                    op.Reversed = op.Undone && op.Ticket.Parse(answer.Result, out var final) && final.State == "refused";
                    yield break;
                }
            }

            var pause = Now + .3;
            while (Now < pause)
                yield return null;
        }
    }

    // The server takes the give back and tells the client to drop the same ids. Asked again afterward: never a silent difference.
    static IEnumerator Undo(Operation op, string[] ids, StashTicket.Receipt? staged = null)
    {
        if (!op.Undone && op.SameProfile() && !ClearQueue(op.Session))
        {
            var until = Now + 6;
            op.Session.FlushOperationQueue();
            while (op.SameProfile() && !ClearQueue(op.Session) && Now < until)
                yield return null;
        }

        if (!op.Undone && op.SameProfile() && ClearQueue(op.Session))
        {
            op.Undone = true;
            Plugin.L.LogInfo($"Reversing unconfirmed delivery of {op.Wish.Id}");
            Comfort.Common.Callback none = (Action<Comfort.Common.IResult>)(_ =>
            {
            });
            op.Session.SendOperationQueued(Newtonsoft.Json.Linq.JObject.Parse(op.Ticket.BackBody(op.Place.Merge)), none);
            var agree = Agree(op, ids);
            while (agree.MoveNext())
                yield return null;
            if (op.Agreed)
            {
                if (op.Reversed)
                {
                    op.End(false, "Placement canceled · nothing added");
                    yield break;
                }

                if (staged is { } delivery)
                {
                    if (!Report(op, delivery))
                        op.End(false, "Placement unconfirmed · inventory still changing");
                    yield break;
                }

                // Agreement on an empty position can also mean that somebody moved,
                // split or consumed the grant. Only the server can confirm a reversal.
                op.End(false, StashTicket.Uncertain);
                yield break;
            }
        }

        op.End(false, StashTicket.Uncertain);
    }

    static IEnumerator Recover(Operation op)
    {
        var pause = Now + 1;
        while (Now < pause)
            yield return null;
        var verify = Resolve(op);
        while (verify.MoveNext())
            yield return null;
    }

    static IEnumerator Resolve(Operation op)
    {
        bool announced = false;
        var failures = 0;
        while (!op.Finished && op.SameProfile())
        {
            // The server serializes a terminal refusal and an in-flight grant on the same gate.
            // A late request then cannot duplicate the next click. Nothing is retried but the receipt.
            bool settle = Now >= op.SentAt + 12;
            Task<string> answer = null;
            try
            {
                answer = settle ? Query(op.Ticket.SettleQuery, StashTicket.Settle) : Query(op.Ticket.ReceiptQuery);
            }
            catch (Exception e)
            {
                if (failures == 0)
                    Runner.Trouble("inventory receipt", e);
            }

            var until = Now + 5;
            while (answer != null && !answer.IsCompleted && Now < until && op.SameProfile())
                yield return null;
            if (!op.SameProfile())
                break;
            if (answer?.IsCompletedSuccessfully == true
                && op.Ticket.Parse(answer.Result, out var reply)
                && reply.State != "unknown")
            {
                if (reply.State == "refused")
                {
                    op.End(
                        false,
                        string.IsNullOrEmpty(reply.Reason)
                            ? "Server refused this item"
                            : op.Deep && reply.Reason.StartsWith(StashTicket.NoRoom, StringComparison.Ordinal)
                                ? "Needs a free place in the stash first"
                                : reply.Reason);
                    yield break;
                }

                if (!op.Ticket.Differs(reply, op.Before, op.Count))
                {
                    var odd = op.Deep
                        ? Undo(op, Related(op, reply.Rows[0]), reply)
                        : Undo(op, reply.Rows.Select(r => r.Id).ToArray());
                    while (odd.MoveNext())
                        yield return null;
                    yield break;
                }

                until = Now + 8;
                while (op.SameProfile())
                {
                    if (StashTicket.Matches(reply, op.Find) && op.Whole(reply))
                    {
                        if (op.Deep)
                        {
                            // A receipt for another stash is never a usable staging row.
                            if (reply.Rows[0].Parent != op.Session.Profile.Inventory.Stash.Id)
                            {
                                op.End(false, StashTicket.Uncertain);
                                yield break;
                            }

                            var on = MoveOn(op, reply);
                            while (on.MoveNext())
                                yield return null;
                            yield break;
                        }

                        try
                        {
                            Learn(op, reply);
                        }
                        catch (Exception e)
                        {
                            Runner.Trouble("known", e);
                        }

                        string where = op.Wish.Equip
                            ? "Equipped"
                            : !op.Place.Exact || op.Place.Parent == op.Session.Profile.Inventory.Stash.Id
                                ? "Added to stash"
                                : op.Place.X.HasValue ? "Added" : "Equipped";
                        op.End(true, op.Named(where));
                        yield break;
                    }

                    if (Now >= until)
                        break;
                    var next = Now + .08;
                    while (Now < next)
                        yield return null;
                }

                // A delayed updater or a lost move callback may bypass the temporary
                // position. Compare both destination IDs without replaying the move.
                if (op.Deep)
                {
                    op.Moved = true;
                    var finish = MoveOn(op, reply);
                    while (finish.MoveNext())
                        yield return null;
                    yield break;
                }

                // The player may have moved it already. Else it is only on the server.
                var ids = reply.Rows.Select(r => r.Id).ToArray();
                var agree = Agree(op, ids);
                while (agree.MoveNext())
                    yield return null;
                if (op.Agreed && ids.Any(id => op.Find(id) != null))
                {
                    // Both inventories can already reflect a later player action.
                    // Preserve that change without claiming the requested drop.
                    if (StashTicket.Matches(reply, op.Find))
                        op.End(true, "Added · " + op.Entry.Short);
                    else
                        op.End(false, "Inventory changed · placement unconfirmed");
                    yield break;
                }

                var undo = Undo(op, ids);
                while (undo.MoveNext())
                    yield return null;
                yield break;
            }

            if (answer?.IsCompletedSuccessfully == true && op.Ticket.ServerChanged(answer.Result))
            {
                op.End(false, "Server restarted · delivery unconfirmed");
                yield break;
            }

            if (!announced && Now - op.SentAt >= 1.5)
            {
                announced = true;
                Data.Browser.Say(false, StashTicket.Waiting);
            }

            failures++;
            if (failures == 7)
                Data.Browser.Say(false, "Waiting for the inventory server…");
            double tick = Now + Math.Min(6, .18 * failures * failures);
            while (Now < tick && op.SameProfile())
                yield return null;
        }

        op.End(false, StashTicket.Uncertain);
    }
}
