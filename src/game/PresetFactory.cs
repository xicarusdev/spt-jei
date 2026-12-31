#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;

namespace XicarusJei;

internal static class PresetFactory
{
    internal static Item Bare(Entry entry, bool current)
    {
        var linkPreset = PresetLibrary.Resolve(entry, current);
        if (linkPreset.Nodes is not { Count: > 0 and <= 500 } || PresetNodes.Key(linkPreset.Nodes) != entry.BuildKey)
            throw new InvalidOperationException("Preset changed. Try again");
        try
        {
            var nodes = PresetNodes.Order(linkPreset.Nodes);
            var parts = new Item[nodes.Count];
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < parts.Length; i++)
            {
                var tpl = nodes[i].Template;
                var factory = Singleton<ItemFactory>.Instance;
                if (!factory.ItemTemplates.TryGetValue(new MongoID(tpl), out var template)
                    || template == null
                    || template.QuestItem
                    || Data.Unsafe(tpl)
                    || string.IsNullOrEmpty(template.Prefab?.path)
                    || !Files.Has(template.Prefab.path))
                    throw new FormatException("Missing part " + PresetLibrary.Name(tpl));
                // Create a fresh empty instance. GetPresetItem would add standard parts.
                var part = Builds.Bare(tpl);
                if (part == null
                    || part.CurrentAddress != null
                    || part.TemplateId.ToString() != tpl
                    || !PresetNodes.Id(part.Id)
                    || !ids.Add(part.Id)
                    || part.StackObjectsCount != 1
                    || part.QuestItem
                    || part.UnlimitedCount
                    || part.TryCast<Ammo>() != null
                    || part.TryCast<UnknownItem>() != null
                    || i == 0 && part.TryCast<Weapon>() == null)
                    throw new FormatException("Cannot add part " + PresetLibrary.Name(tpl));
                part.SpawnedInSession = false;
                parts[i] = part;
            }

            // Children are attached bottom-up so each slot checks the complete subassembly.
            for (int i = parts.Length - 1; i > 0; --i)
            {
                var node = nodes[i];
                var parent = parts[node.Parent];
                var child = parts[i];
                var slot = parent.TryCast<ContainerCollection>()?.GetContainer(node.Slot)?.TryCast<Slot>();
                if (slot == null
                    || slot.ParentItem?.Pointer != parent.Pointer
                    || slot.ContainedItem != null
                    || !slot.CheckCompatibility(child)
                    || slot.AddWithoutRestrictions(child).Failed
                    || slot.ContainedItem?.Pointer != child.Pointer
                    || child.Parent?.Container?.Pointer != slot.Pointer)
                    throw new FormatException("Part does not fit " + PresetLibrary.Name(node.Template) + " / " + node.Slot);
            }

            var weapon = parts[0];
            var complete = GiveGame.Parts(weapon);
            if (complete.Count != parts.Length || !ids.SetEquals(complete.Select(x => x.Id)))
                throw new FormatException("This gun is missing parts");
            if (new GiveGame().Wrong(weapon)is { } why)
                throw new FormatException(why);
            var cells = weapon.CalculateCellSize();
            if (cells.X < 1 || cells.Y < 1)
                throw Reasons.Broken("Weapon size unavailable");
            if (entry.Wide != cells.X || entry.High != cells.Y || entry.Weight != weapon.TotalWeight)
            {
                entry.Wide = cells.X;
                entry.High = cells.Y;
                entry.Weight = weapon.TotalWeight;
                Data.Browser.SizeChanged(entry);
            }

            return weapon;
        }
        catch (FormatException error)
        {
            if (error.InnerException != null)
                Runner.Trouble("preset " + entry.Key, Reasons.Detail(error));
            PresetLibrary.Reject(entry, error.Message);
            throw;
        }
    }

    internal static Item Prepare(Wish wish)
    {
        var tile = PresetLibrary.Match(wish) ?? throw new InvalidOperationException("Builds changed. Try again");
        var built = Bare(tile, true);
        ItemOptions.LoadPreset(built, wish);
        if (new GiveGame().Wrong(built)is { } why)
            throw new InvalidOperationException(why);
        foreach (var part in GiveGame.Parts(built))
        {
            if (part.QuestItem || string.IsNullOrEmpty(part.Prefab?.path) || !Files.Has(part.Prefab.path))
                throw new InvalidOperationException("No model for " + PresetLibrary.Name(part.TemplateId.ToString()));
            part.SpawnedInSession = false;
        }

        return built;
    }
}
