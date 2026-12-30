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
    public double Clock => Time.realtimeSinceStartupAsDouble; public bool Ground => Plugin.Ground.Value;
    public void Log(string line, Exception e = null) { if (e != null) Runner.Trouble(line, e); else Plugin.L.LogInfo(line); }

    internal static Player Me(out string why)
    {
        why = "Only in a raid"; if (!Singleton<GameWorld>.Instantiated) return null; var w = Singleton<GameWorld>.Instance; if (w == null || w.TryCast<HideoutGameWorld>() != null) return null;
        var p = w.MainPlayer; if (p == null || p.HealthController is not { IsAlive: true }) return null;
        why = "Only in a raid alone"; if (p.InventoryController?.TryCast<Player.SinglePlayerInventoryController>() == null) return null;
        why = null; return p;
    }
    static Player Must() => Me(out var why) ?? throw new Exception(why);
    public string Owner(out string why) { var me = Me(out why); return me == null ? null : $"{Singleton<GameWorld>.Instance.Pointer} {me.ProfileId} {me.InventoryController.Pointer}"; }

    public Func<Answer> Load(Item item)
    {
        var keys = new Il2CppSystem.Collections.Generic.List<ResourceKey>();
        foreach (var p in Parts(item)) { if (!string.IsNullOrEmpty(p.Prefab?.path)) keys.Add(p.Prefab); foreach (var k in Il2CppSystem.Linq.Enumerable.ToArray(p.Template.AllResources)) if (!string.IsNullOrEmpty(k?.path)) keys.Add(k); }
        var load = Singleton<ObjectsFactory>.Instance.LoadBundlesAndCreatePools(ObjectsFactory.PoolsCategory.Raid, ObjectsFactory.AssemblyType.Local, keys.Cast<Il2CppSystem.Collections.Generic.ICollection<ResourceKey>>(), Diz.Jobs.JobYieldPriority.General, null, default);
        return () => !load.IsCompleted ? Answer.Open : load.IsFaulted ? throw new Exception(Reading.Short(new Exception(load.Exception?.ToString()))) : load.IsCanceled ? throw new Exception("The game canceled it") : Answer.Yes;
    }

    public IMove Find(Item item)
    {
        var me = Must();
        if(quick)
        {
            var choice=QuickMoves.Gear(me.InventoryController,item,wear);
            if(choice==null || !me.InventoryController.CanExecute(choice))return null;
            return new Move { To=me.InventoryController, What=choice };
        }
        var bags = new Il2CppSystem.Collections.Generic.List<CompoundItem>();
        foreach (var s in new[] { EquipmentSlot.Pockets, EquipmentSlot.TacticalVest, EquipmentSlot.Backpack, EquipmentSlot.SecuredContainer }) if (me.Inventory.Equipment.GetSlot(s)?.ContainedItem?.TryCast<CompoundItem>() is { } bag) bags.Add(bag);
        var place = ItemManipulator.QuickFindAppropriatePlace(item, me.InventoryController, bags.Cast<Il2CppSystem.Collections.Generic.IEnumerable<CompoundItem>>(), Order.TryMerge | Order.PrioritizeTargetsOrder | Order.IgnoreItemParent, true);
        if (!place.Succeeded) return null; var what = place.Value.Cast<IOperationResult>();
        if (!me.InventoryController.CanExecute(what)) throw new Exception("Your inventory is busy. Try again");
        return new Move { To = me.InventoryController, What = what };
    }
    sealed class Move : IMove
    {
        internal ItemController To; internal IOperationResult What;
        public Answer Said { get; private set; } public string Error { get; private set; }
        public void Go() => To.RunNetworkTransaction(What, (Callback)(Action<IResult>)(r => { Error = r?.Error; Said = r == null || r.Succeed ? Answer.Yes : Answer.No; }));
    }
    public bool Drop(Item item) { var me = Must(); item.CurrentAddress = null; return Singleton<GameWorld>.Instance.ThrowItem(item, me.Cast<IPlayer>(), new Il2CppSystem.Nullable<Vector3>()) != null; }
    public bool Has(Item item) { var id = item.Id; return Parts(Must().Inventory.Equipment).Any(p => p.Id == id); }

    public IReadOnlyList<string> Unknown(Item item) { var profile = Must().Profile; return Parts(item).Where(p => !profile.Examined(p)).Select(p => p.TemplateId.ToString()).Distinct().ToList(); }
    public void Learn(string template) { var profile = Must().Profile; var id = new MongoID(template); if (!profile.Examined(id)) profile.LearnInEncyclopedia(id); }
    public void Search(Item item) => Search(Must().SearchController?.TryCast<ActiveSearchController>(), item);
    public void Arrived(Item item) => Settle(Must().SearchController?.TryCast<ActiveSearchController>(), item);
}
