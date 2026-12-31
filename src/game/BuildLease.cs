using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using Diz.DependencyManager;
using Diz.Resources;
using UnityEngine;

namespace XicarusJei;

// Caller owns one lease per in-flight grant on Unity's main thread.
internal sealed class BuildLease : IDisposable
{
    readonly IEasyAssets assets;
    readonly List<ResourceKey> prefabs = new();
    DependencyGraph<IEasyBundle>.Token held;
    bool checkedAssets;

    internal BuildLease(IEnumerable<ItemTemplate> selected)
    {
        if (!Singleton<IEasyAssets>.Instantiated)
            throw new InvalidOperationException("Assets not ready");
        assets = Singleton<IEasyAssets>.Instance;
        var graph = assets.System;
        var keys = new Il2CppSystem.Collections.Generic.List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(ResourceKey key)
        {
            if (string.IsNullOrEmpty(key?.path) || !seen.Add(key.path))
                return;
            if (!graph.Nodes.ContainsKey(key.path))
                throw new InvalidOperationException("Missing bundle " + key.path);
            keys.Add(key.path);
        }

        foreach (var itemTemplate in selected)
        {
            if (string.IsNullOrEmpty(itemTemplate?.Prefab?.path))
                throw new InvalidOperationException("Missing prefab");
            prefabs.Add(itemTemplate.Prefab);
            Add(itemTemplate.Prefab);
            if (itemTemplate.AllResources != null)
                foreach (var k in Il2CppSystem.Linq.Enumerable.ToArray(itemTemplate.AllResources))
                    Add(k);
        }

        if (keys.Count == 0)
            throw new InvalidOperationException("No selected parts");
        held = graph.Retain(keys.Cast<Il2CppSystem.Collections.Generic.IEnumerable<string>>(), null, default);
    }

    internal bool Ready()
    {
        if (held == null)
            throw new ObjectDisposedException(nameof(BuildLease));
        if (checkedAssets)
            return true;
        var task = held.LoadingJob;
        if (!task.IsCompleted)
            return false;
        if (task.IsCanceled || task.IsFaulted)
            throw new InvalidOperationException("Model load failed");
        var nodes = held.Nodes;
        if (nodes == null || nodes.Count == 0)
            throw new InvalidOperationException("No bundles retained");
        for (int i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i].Data.Cast<ILoadable>();
            if (node.LoadState.Value != ELoadState.Loaded)
                throw new InvalidOperationException("Bundle failed " + node.Key);
        }

        foreach (var k in prefabs)
        {
            if (!assets.System.Nodes.ContainsKey(k.path) || assets.GetAsset<GameObject>(k.path, k.rcid) == null)
                throw new InvalidOperationException("No model for " + k.path);
        }

        return checkedAssets = true;
    }

    public void Dispose()
    {
        var token = held;
        held = null;
        token?.Release();
    }
}
