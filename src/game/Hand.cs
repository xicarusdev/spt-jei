// An item on the pointer. The picture, the turning with R, the green and red cells and the drop itself are the game's own
// (DraggedItemView, GridView, SlotView), so its checks and rules count. When it ends without a drop is in core/Giving.cs.
using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace XicarusJei;

// the way in for anything outside of the list that wants an item on the pointer. An item in Wish.Copy is only read, it stays
// where it is however the drag ends
static class Pointer
{
    static GiveAction Giver => Data.Browser.Actions.OfType<GiveAction>().FirstOrDefault();

    // null: possible now, else why not
    internal static string Blocked() => Giver is { } giveAction ? giveAction.Blocked() : "Giving is off";
    // hangs on the pointer until the button is let go, or with Wish.Placed until a click
    internal static void Start(Wish w, Action<Outcome> done) => Go(w, () => new Hand(w.Placed, w.Copy as Item), done);
    // straight into this grid or slot at the pointer's place, onto this item if one is given. The game's own rules decide as
    // with a drop by hand
    internal static void Into(Wish w, IContainerView place, ItemContext on, Action<Outcome> done)
        => Go(w, () => new Hand(place, on, w.Copy as Item), done);
    // true: something hung there and is gone now
    internal static bool Cancel() => Hand.Cancel();
    static void Go(Wish w, Func<Hand> create, Action<Outcome> done)
    {
        if (Blocked()is { } why)
        {
            done(new Outcome(false, why));
            return;
        }

        Giver.Drag(w, create, done);
    }
}

sealed class Hand : IHand<Item>
{
    readonly IContainerView into;
    readonly ItemContext onto;
    readonly DropAddress requested;
    readonly Vector2 requestedAt;

    // A direct request can sit in the queue for a frame. Bind the destination and the
    // source family before registering the pending hand, just as for a normal copy.
    internal Hand(IContainerView place, ItemContext on, Item source) : this(source)
    {
        into = place ?? throw new ArgumentNullException(nameof(place));
        onto = on;
        requested = Land.Destination(place, on);
        requestedAt = Input.mousePosition;
        state = Held.Dropped;
        current = this;
    }

    static Hand current;
    readonly bool placed;
    readonly int born;
    Held state = Held.Yes;
    DraggedItemView view;
    RawImage face;
    Item item;
    Land land;
    static Il2CppSystem.Collections.Generic.List<RaycastResult> hits;
    readonly CopyOrigin origin;
    readonly Item original;
    readonly IntPtr originalAddress;
    Hand(Item source)
    {
        original = source;
        originalAddress = source?.CurrentAddress?.Pointer ?? IntPtr.Zero;
        origin = ItemCopy.Origin(source);
        born = Time.frameCount;
    }

    // A placed copy stays on the pointer until a click. A normal drag ends on release.
    internal Hand(bool placed, Item source = null) : this(source)
    {
        this.placed = placed;
        current = this;
    }

    bool ProtectsSource(DropAddress target, bool checkCurrentParts)
    {
        if (original == null)
            return true;
        if (originalAddress == IntPtr.Zero || original.CurrentAddress?.Pointer != originalAddress)
            return false;
        if (origin.Conflicts(target.Parent, target.TargetId, target.Occupant))
            return false;
        // A new attachment can join the source after a copy has been picked up.
        return !checkCurrentParts || !ItemCopy.Origin(original).Conflicts(target.Parent, target.TargetId, target.Occupant);
    }

    // the item for a drag is being made
    internal static bool Making => current != null && current.item == null;
    internal static bool Busy => current?.view != null;
    internal static bool Pending => current != null;

    static int consumed = -1;
    internal static bool UsedButton => consumed == Time.frameCount;

    // Escape
    internal static bool Cancel()
    {
        if (!Pending)
            return false;
        current.state = Held.Gone;
        return true;
    }

    // the game asks whether an item is known before it goes into a slot. The one that is just being given is
    internal static bool Knows(Item i) => current?.item is { } mine && i != null && mine.Pointer == i.Pointer;

    internal bool Canceled => state == Held.Gone;

    static int left = -1, right = -1;
    static void Consume(int button)
    {
        consumed = Time.frameCount;
        if (button == 0)
            left = consumed;
        else if (button == 1)
            right = consumed;
    }

    internal static void TrackButtons()
    {
        if (!Controls.Allowed || !Application.isFocused)
        {
            left = right = -1;
            return;
        }

        if (!Input.GetMouseButton(0) && !Input.GetMouseButtonUp(0))
            left = -1;
        if (!Input.GetMouseButton(1) && !Input.GetMouseButtonUp(1))
            right = -1;
        if (current is not { placed: true, state: Held.Yes } hand || hand.born == Time.frameCount)
            return;
        if (Input.GetMouseButtonDown(0))
            Consume(0);
        if (Input.GetMouseButtonDown(1))
            Consume(1);
    }

    internal static bool Owns(int button)
    {
        if (!Controls.Allowed || !Panel.Visible || button < 0 || button > 1)
            return false;
        if (current is { placed: true, state: Held.Yes } hand && hand.born != Time.frameCount && Input.GetMouseButtonDown(button))
            Consume(button);
        var start = button == 0 ? left : right;
        return start >= 0
            && (start == Time.frameCount
                || !Input.GetMouseButtonDown(button) && (Input.GetMouseButton(button) || Input.GetMouseButtonUp(button)));
    }

    public Held Now
    {
        get
        {
            if (state == Held.Gone || !Panel.Visible || !Controls.Allowed)
                return state = Held.Gone;
            if (!Application.isFocused || Controls.ConsoleOpen || Controls.SettingsOpen)
                return state = Held.Gone;
            if (state == Held.Dropped)
                return state;
            if (placed)
            {
                if (Time.frameCount == born)
                    return state;
                TrackButtons();
                if (Input.GetMouseButtonDown(1))
                    return state = Held.Gone;
                if (Input.GetMouseButtonDown(0))
                    state = Held.Dropped;
            }
            else if (!Input.GetMouseButton(0))
                state = Held.Dropped;
            return state;
        }
    }

    public void Lift(Item i)
    {
        item = i;
        var itemUiContext = ItemUiContext.Instance ?? throw new Exception("Your inventory is closed");
        view = DraggedItemView.Create(
            new DefaultItemContext(i, EItemViewType.Inventory),
            ItemRotation.Horizontal,
            Color.white,
            itemUiContext);
        // until the game has drawn its own picture ours hangs there
        var rectTransform = Panel.Node("JeiFace", view.transform);
        rectTransform.anchorMin = rectTransform.anchorMax = rectTransform.pivot = new Vector2(.5f, .5f);
        face = rectTransform.gameObject.AddComponent<RawImage>();
        face.raycastTarget = false;
        Follow();
    }

    public void Follow()
    {
        if (view == null)
            throw new Exception("The drag was lost. Try again");
        Look(out var pointerEventData, out var place, out var target);
        view.OnDrag(pointerEventData);
        view.UpdateTargetUnderCursor(place, target);
        Face();
    }

    void Face()
    {
        if (face == null)
            return;
        var own = view._mainImage != null && view._mainImage.gameObject.activeSelf && view._mainImage.sprite != null;
        if (own || !Album.Of(item.TemplateId.ToString(), out var page, out var part, out var w, out var h))
        {
            face.enabled = false;
            return;
        }

        face.enabled = true;
        face.texture = page;
        face.uvRect = part;
        var cells = item.CalculateCellSize();
        var k = Math.Min(cells.X * XicarusJei.Look.Cell / w, cells.Y * XicarusJei.Look.Cell / h);
        face.rectTransform.sizeDelta = new Vector2(w * k, h * k);
        face.rectTransform.rotation = view._mainImage != null ? view._mainImage.transform.rotation : Quaternion.identity;
    }

    // what is under the pointer, as the game's own drag looks for it: the nearest grid or slot, and the item that lies there
    static void Look(out PointerEventData e, out IContainerView place, out ItemContext target)
    {
        place = null;
        target = null;
        var eventSystem = EventSystem.current ?? throw new Exception("The drag was lost. Try again");
        e = new PointerEventData(eventSystem)
        {
            position = Input.mousePosition
        };
        hits ??= new();
        hits.Clear();
        eventSystem.RaycastAll(e, hits);
        if (hits.Count == 0)
            return;
        e.pointerCurrentRaycast = hits[0];
        var gameObjectO = hits[0].gameObject;
        if (gameObjectO == null || Panel.Owns(gameObjectO.transform))
            return;
        var grid = gameObjectO.GetComponentInParent<GridView>();
        var slot = gameObjectO.GetComponentInParent<SlotView>();
        if (grid == null && slot == null)
            return;
        if (grid != null && slot != null)
        {
            if (grid.transform.IsChildOf(slot.transform))
                slot = null;
            else
                grid = null;
        }

        place = grid != null ? grid.Cast<IContainerView>() : slot.Cast<IContainerView>();
        var on = gameObjectO.GetComponentInParent<ItemView>();
        if (on != null && on.transform.IsChildOf(grid != null ? grid.transform : slot.transform))
            target = on.ItemContext;
    }

    public IMove Drop(Item i)
    {
        Follow();
        Look(out _, out var place, out var target);
        if (into != null)
        {
            if (!requested.Same(Land.Destination(into, onto)))
                return null;
            place = into;
            target = onto;
        }

        if (place == null)
            return null;
        view.enabled = false;
        var grid = place.TryCast<GridView>();
        var slot = grid == null ? place.TryCast<SlotView>() : null;
        if (grid == null && slot == null)
            return null;
        if (into != null && grid != null)
        {
            var at = Input.mousePosition;
            if (at.x != requestedAt.x || at.y != requestedAt.y)
                return null;
        }

        return land = new Land
        {
            Source = this,
            Item = i,
            From = view.ItemContext,
            Target = target,
            Grid = grid,
            Slot = slot,
            At = grid != null ? grid.gameObject : slot.gameObject
        }.Capture();
    }

    public void Away()
    {
        var draggedItemView = view;
        var overlay = face;
        view = null;
        face = null;
        if (land == null && current == this)
            current = null;
        try
        {
            if (overlay != null)
            {
                try
                {
                    overlay.enabled = false;
                }
                finally
                {
                    UnityEngine.Object.Destroy(overlay.gameObject);
                }
            }
        }
        finally
        {
            // This view is pooled by EFT. Return it even if the temporary overlay vanished.
            if (draggedItemView != null)
            {
                try
                {
                    draggedItemView.enabled = true;
                }
                finally
                {
                    draggedItemView.Kill();
                }
            }
        }
    }

    // all is said about it
    internal void End()
    {
        land = null;
        if (current == this)
            current = null;
        Away();
    }

    sealed class Land : IMove
    {
        internal Item Item;
        internal DragItemContext From;
        internal ItemContext Target;
        internal GridView Grid;
        internal SlotView Slot;
        internal GameObject At;
        Il2CppSystem.Threading.Tasks.Task task;
        IntPtr home;
        int had, last;
        double ended = -1;
        long epoch;
        internal Hand Source;
        DropAddress atDrop;
        bool denied, ammo;

        internal static DropAddress Destination(IContainerView place, ItemContext target)
        {
            var grid = place.TryCast<GridView>();
            return Address(grid, grid == null ? place.TryCast<SlotView>() : null, target, null);
        }

        DropAddress Address() => Address(Grid, Slot, Target, From);
        static DropAddress Address(GridView gridView, SlotView slotView, ItemContext context, DragItemContext from)
        {
            var target = context?.Item;
            if (context != null && (target == null || !context.Searched || target.CurrentAddress == null))
                return default;
            var grid = gridView != null ? gridView.Grid : null;
            var slot = slotView != null ? slotView.Slot : null;
            var location = grid != null && from != null ? gridView.CalculateItemLocation(from) : null;
            if (grid != null && from != null && location == null)
                return default;
            return new DropAddress(
                grid?.Pointer ?? slot?.Pointer ?? IntPtr.Zero,
                grid?.ParentItem?.Id ?? slot?.ParentItem?.Id ?? "",
                slot?.ContainedItem?.Id ?? "",
                target?.Pointer ?? IntPtr.Zero,
                target?.Id ?? "",
                target?.CurrentAddress?.Pointer ?? IntPtr.Zero,
                location?.x ?? -1,
                location?.y ?? -1,
                from != null ? (int)from.ItemRotation : -1);
        }

        internal Land Capture()
        {
            epoch = Controls.Epoch;
            atDrop = Address();
            return this;
        }

        public bool There
            => current == Source
                && !Source.Canceled
                && epoch == Controls.Epoch
                && At != null
                && At.activeInHierarchy
                && atDrop.Same(Address());

        bool Ready()
            => Controls.Allowed
                && Data.Gives
                && Data.Browser.Cheats
                && Panel.Visible
                && !Controls.ConsoleOpen
                && !Controls.SettingsOpen
                && Application.isFocused
                && From?.Item != null
                && From.Item.Pointer == Item.Pointer
                && There;
        public string Error { get; private set; }
        static double now => Time.realtimeSinceStartupAsDouble;

        static IntPtr Owner(Item i) => i.CurrentAddress == null ? IntPtr.Zero : i.Parent?.GetOwner()?.Pointer ?? IntPtr.Zero;

        public void Go()
        {
            denied = true;
            if (!Ready())
                return;
            if (!Source.ProtectsSource(atDrop, false))
            {
                Error = "The original changed or is in the way. Drop the copy somewhere else";
                return;
            }

            // Native AcceptItem has fast paths. Run the same simulation the normal drag uses first.
            bool ok = Grid != null ? Grid.CanAccept(From, Target, out var plan) : Slot.CanAccept(From, Target, out plan);
            if (!ok || !plan.Succeeded || plan.Value == null)
            {
                Error = "The item no longer fits here";
                return;
            }

            var value = plan.Value;
            var destruction = value.TryCast<IPossibleDestroyResult>();
            if (!DropRules.Safe(
                ok,
                plan.Succeeded,
                value.TryCast<SwapResult>() != null,
                destruction != null && (destruction.ItemsDestroyRequired || destruction.DestroysMainItem)))
            {
                Error = "This drop would replace or destroy an existing item";
                return;
            }

            home = Owner(Item);
            had = last = Item.StackObjectsCount;
            ammo = Item.TryCast<Ammo>() != null
                && (Target?.Item?.TryCast<Magazine>() != null
                    || Target?.Item?.TryCast<Weapon>() != null
                    || Slot?.Slot?.ContainedItem?.TryCast<Weapon>() != null);
            // CanAccept runs native code. A gate, item context or pooled view can change under it.
            if (!Ready())
                return;
            if (!Source.ProtectsSource(atDrop, true))
            {
                Error = "The source changed. Pick up a fresh copy.";
                return;
            }

            denied = false;
            task = Grid != null ? Grid.AcceptItem(From, Target) : Slot.AcceptItem(From, Target);
        }

        public Answer Said
        {
            get
            {
                if (denied)
                    return Answer.No;
                if (task == null)
                    return Answer.Open;
                var over = task.IsCompleted;
                bool fault = over && (task.IsFaulted || task.IsCanceled);
                if (fault)
                {
                    Error = task.IsCanceled ? "Move canceled" : Reading.Short(new Exception(task.Exception?.ToString()));
                    return Answer.No;
                }

                if (!over)
                    return Answer.Open;
                if (ended < 0)
                    ended = now;
                bool arrived = DropRules.Arrived(home, Owner(Item), had, Item.StackObjectsCount);
                return DropRules.Result(fault, over, arrived, now - ended, Splits, ammo);
            }
        }

        static bool Splits
        {
            get
            {
                var splitDialog = ItemUiContext.Instance?.SplitDialog;
                return splitDialog != null && splitDialog.gameObject.activeInHierarchy;
            }
        }

        // the game's window for how many is open, or rounds still go into the magazine one by one
        public bool Asks
        {
            get
            {
                var n = Item.StackObjectsCount;
                var goes = n != last;
                last = n;
                return goes || Splits;
            }
        }
    }
}
