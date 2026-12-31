// Gives an item through the game's own move, exactly as if it had been picked up: so what is saved after the raid is what the
// game itself wrote.
// The order of the steps and what happens when one fails is in core/Giving.cs, here is only what the game does in each. How the
// item is made is in GiveItem.cs.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;
using Order = EFT.InventoryLogic.ItemManipulator.EMoveItemOrder;

namespace XicarusJei;

sealed partial class GiveGame : IGiveGame<Item>
{
    public double Clock => Time.realtimeSinceStartupAsDouble;
    public bool Ground => Plugin.Ground.Value;

    public void Log(string line, Exception e = null)
    {
        if (e != null)
            Runner.Trouble(line, e);
        else
            Plugin.L.LogInfo(line);
    }

    // only where this game itself keeps the inventory: a raid alone. In the hideout and with others the server or the host keeps
    // its own books
    internal static Player Me(out string why)
    {
        why = "Only in a raid";
        if (!Singleton<GameWorld>.Instantiated)
            return null;
        var gameWorld = Singleton<GameWorld>.Instance;
        if (gameWorld == null || gameWorld.TryCast<HideoutGameWorld>() != null)
            return null;
        var player = gameWorld.MainPlayer;
        if (player == null || player.HealthController is not { IsAlive: true })
            return null;
        why = "Only in a raid alone";
        if (player.InventoryController?.TryCast<Player.SinglePlayerInventoryController>() == null)
            return null;
        why = null;
        return player;
    }

    static Player Must() => Me(out var why) ?? throw new Exception(why);
    public string Owner(out string why)
    {
        var player = Me(out why);
        return player == null
            ? null
            : $"{Singleton<GameWorld>.Instance.Pointer} {player.ProfileId} {player.InventoryController.Pointer}";
    }

    // its models, as for loot: a gun without them cannot be held and nothing could be dropped
    public Func<Answer> Load(Item item)
    {
        var keys = new Il2CppSystem.Collections.Generic.List<ResourceKey>();
        foreach (var itemP in Parts(item))
        {
            if (!string.IsNullOrEmpty(itemP.Prefab?.path))
                keys.Add(itemP.Prefab);
            foreach (var k in Il2CppSystem.Linq.Enumerable.ToArray(itemP.Template.AllResources))
                if (!string.IsNullOrEmpty(k?.path))
                    keys.Add(k);
        }

        var load = Singleton<ObjectsFactory>.Instance.LoadBundlesAndCreatePools(
            ObjectsFactory.PoolsCategory.Raid,
            ObjectsFactory.AssemblyType.Local,
            keys.Cast<Il2CppSystem.Collections.Generic.ICollection<ResourceKey>>(),
            Diz.Jobs.JobYieldPriority.General,
            null,
            default);
        return () => !load.IsCompleted
            ? Answer.Open
            : load.IsFaulted
                ? throw new Exception(Reading.Short(new Exception(load.Exception?.ToString())))
                : load.IsCanceled ? throw new Exception("The game canceled it") : Answer.Yes;
    }

    public IMove Find(Item item)
    {
        var player = Must();
        if (quick)
        {
            var choice = QuickMoves.Gear(player.InventoryController, item, wear);
            if (choice == null || !player.InventoryController.CanExecute(choice))
                return null;
            return new Move
            {
                To = player.InventoryController,
                What = choice
            };
        }

        var bags = new Il2CppSystem.Collections.Generic.List<CompoundItem>();
        foreach (var s in new[]
        {
            EquipmentSlot.Pockets,
            EquipmentSlot.TacticalVest,
            EquipmentSlot.Backpack,
            EquipmentSlot.SecuredContainer
        }

        )
            if (player.Inventory.Equipment.GetSlot(s)?.ContainedItem?.TryCast<CompoundItem>()is { } bag)
                bags.Add(bag);
        var place = ItemManipulator.QuickFindAppropriatePlace(
            item,
            player.InventoryController,
            bags.Cast<Il2CppSystem.Collections.Generic.IEnumerable<CompoundItem>>(),
            Order.TryMerge | Order.PrioritizeTargetsOrder | Order.IgnoreItemParent,
            true);
        if (!place.Succeeded)
            return null;
        var what = place.Value.Cast<IOperationResult>();
        // the game says no to such a move and then does it all the same, so it is not even asked
        if (!player.InventoryController.CanExecute(what))
            throw new Exception("Your inventory is busy. Try again");
        return new Move
        {
            To = player.InventoryController,
            What = what
        };
    }

    sealed class Move : IMove
    {
        internal ItemController To;
        internal IOperationResult What;
        public Answer Said { get; private set; }
        public string Error { get; private set; }

        public void Go() => To.RunNetworkTransaction(What, (Callback)(Action<IResult>)(r =>
        {
            Error = r?.Error;
            Said = r == null || r.Succeed ? Answer.Yes : Answer.No;
        }));
    }

    public bool Drop(Item item)
    {
        var player = Must();
        item.CurrentAddress = null;
        return Singleton<GameWorld>.Instance.ThrowItem(item, player.Cast<IPlayer>(), new Il2CppSystem.Nullable<Vector3>()) != null;
    }

    public bool Has(Item item)
    {
        var id = item.Id;
        return Parts(Must().Inventory.Equipment).Any(p => p.Id == id);
    }

    // else it is an unknown thing and no gun reloads with it. No experience for it
    public IReadOnlyList<string> Unknown(Item item)
    {
        var profile = Must().Profile;
        return Parts(item).Where(p => !profile.Examined(p)).Select(p => p.TemplateId.ToString()).Distinct().ToList();
    }

    public void Learn(string template)
    {
        var profile = Must().Profile;
        var id = new MongoID(template);
        if (!profile.Examined(id))
            profile.LearnInEncyclopedia(id);
    }

    public void Search(Item item) => Search(Must().SearchController?.TryCast<ActiveSearchController>(), item);
    public void Arrived(Item item) => Settle(Must().SearchController?.TryCast<ActiveSearchController>(), item);
}
