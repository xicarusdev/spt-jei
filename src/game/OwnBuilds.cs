using System;
using System.Collections.Generic;
using System.Threading;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using SPTushonka.Reflection.Utils;

namespace XicarusJei;

internal static class OwnBuilds
{
    static int main;
    internal static void BindMainThread() => Interlocked.CompareExchange(ref main, Environment.CurrentManagedThreadId, 0);
    static bool Id(string s) => s?.Length == 24 && s.Trim('0').Length > 0 && Array.TrueForAll(s.ToCharArray(), Uri.IsHexDigit);

    // Discard the old list on false. No native objects escape.
    internal static bool TryRead(out List<LinkPreset> builds, string only = null)
    {
        builds = new();
        try
        {
            var rows = Rows(builds, only);
            while (rows.MoveNext())
            {
            }

            return true;
        }
        catch
        {
            builds = new();
            return false;
        }
    }

    // the same, one build in a step. It throws when it cannot be read or something has changed on the way
    internal static IEnumerator<int> Rows(List<LinkPreset> into, string only = null)
    {
        if (Environment.CurrentManagedThreadId != Volatile.Read(ref main))
            throw new InvalidOperationException("wrong thread");
        var session = PatchConstants.BackEndSession;
        var store = session?.WeaponBuildsStorage;
        var table = store?.WeaponBuilds;
        if (table == null || store._session?.Pointer != session.Pointer || !Singleton<ItemFactory>.Instantiated)
            throw new InvalidOperationException("no builds");
        foreach (var pair in table)
        {
            if (only != null && pair.Key.ToString() != only)
                continue;
            var b = pair.Value;
            if (b == null)
                continue;
            var p = new LinkPreset
            {
                Id = pair.Key.ToString(),
                Own = true
            };
            p.Name = p.Id;
            var skip = false;
            try
            {
                if (b.FromPreset)
                    skip = true;
                else
                {
                    var name = b.HandbookName?.Trim();
                    if (string.IsNullOrEmpty(name))
                        name = b.ItemIconName?.Trim();
                    if (!string.IsNullOrEmpty(name))
                        p.Name = name.Length > 140 ? name.Substring(0, char.IsHighSurrogate(name[139]) ? 139 : 140) : name;
                    p.Root = b.Item?.TemplateId.ToString();
                    if (!Id(p.Id) || p.Id != b.Id.ToString())
                        (p.Error, p.Detail) = (Reasons.Preset, "Invalid build ID");
                    else
                        ReadTree(b.Item, p);
                }
            }
            catch (FormatException e)
            {
                (p.Error, p.Detail) = (e.Message, e.InnerException?.Message);
            }
            catch
            {
                p.Error = "Build unavailable";
            }

            if (!skip)
            {
                if (p.Error != null)
                {
                    p.Nodes.Clear();
                    p.Parts.Clear();
                }

                into.Add(p);
            }

            yield return 0;
        }

        if (PatchConstants.BackEndSession?.Pointer != session.Pointer
            || session.WeaponBuildsStorage?.Pointer != store.Pointer
            || store.WeaponBuilds?.Pointer != table.Pointer)
            throw new InvalidOperationException("changed");
    }

    static bool Feed(Item parent, IContainer c)
    {
        if (parent.TryCast<Magazine>()?.Cartridges?.Pointer == c.Pointer)
            return true;
        var chambers = parent.TryCast<Weapon>()?.Chambers ?? parent.TryCast<CylinderMagazine>()?.Camoras;
        if (chambers != null)
            foreach (var chamber in chambers)
                if (chamber?.Pointer == c.Pointer)
                    return true;
        return false;
    }

    static void ReadTree(Item root, LinkPreset p)
    {
        var seen = new HashSet<IntPtr>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var templates = Singleton<ItemFactory>.Instance.ItemTemplates;
        void Visit(Item item, int parent, string slot, int depth)
        {
            if (item == null
                || depth > 30
                || seen.Count >= 500
                || !seen.Add(item.Pointer)
                || string.IsNullOrEmpty(item.Id)
                || !ids.Add(item.Id))
                throw Reasons.Broken("Invalid part: " + slot);
            string tpl = item.TemplateId.ToString();
            if (!Id(tpl)
                || item.TryCast<UnknownItem>() != null
                || !templates.TryGetValue(item.TemplateId, out var itemTemplate)
                || itemTemplate == null)
                throw new FormatException("Missing part " + tpl);
            if (item.StackObjectsCount != 1
                || item.QuestItem
                || item.UnlimitedCount
                || (parent < 0 && item.TryCast<Weapon>() == null))
                throw new FormatException("Cannot add part " + tpl);
            int here = p.Nodes.Count;
            p.Nodes.Add(new PresetNode { Template = tpl, Parent = parent, Slot = slot });
            if (parent >= 0)
                p.Parts.Add(tpl);
            if (item.TryCast<ContainerCollection>()is not { } owner)
                return;
            var occupied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var containers = owner.Containers.GetEnumerator();
            var next = containers.Cast<Il2CppSystem.Collections.IEnumerator>();
            int count = 0;
            while (next.MoveNext())
            {
                var container = containers.Current;
                if (++count > 1000 || container == null)
                    throw Reasons.Broken("Invalid slots: " + tpl);
                var children = container.Items.GetEnumerator();
                var step = children.Cast<Il2CppSystem.Collections.IEnumerator>();
                int n = 0;
                while (step.MoveNext())
                {
                    var child = children.Current;
                    if (++n > 4096
                        || child == null
                        || container.ParentItem?.Pointer != item.Pointer
                        || child.Parent?.Container?.Pointer != container.Pointer)
                        throw Reasons.Broken("Disconnected: " + container.ID);
                    if (Feed(item, container))
                    {
                        if (child.TryCast<Ammo>() == null)
                            throw Reasons.Broken("Invalid feed: " + container.ID);
                        continue;
                    }

                    if (container.TryCast<Slot>()is not { } at
                        || child.TryCast<Ammo>() != null
                        || string.IsNullOrWhiteSpace(container.ID)
                        || !occupied.Add(container.ID)
                        || at.ContainedItem?.Pointer != child.Pointer
                        || !at.CheckCompatibility(child))
                        throw new FormatException("Part does not fit " + child.TemplateId + " / " + container.ID);
                    Visit(child, here, container.ID, depth + 1);
                }
            }
        }

        Visit(root, -1, "", 0);
    }
}
