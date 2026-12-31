#nullable enable
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI.Routing;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Loaders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Request;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils.Cloners;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace XicarusJei;

public sealed record StashWish : BaseInteractionRequestData
{
    public const string Operation = "XicarusJeiGive";
    [JsonPropertyName("requestId")]
    public string? RequestId { get; set; }

    [JsonPropertyName("epoch")]
    public string? Epoch { get; set; }

    [JsonPropertyName("cheats")]
    public bool Cheats { get; set; }

    [JsonPropertyName("tpl")]
    public string? Tpl { get; set; }

    [JsonPropertyName("copyId")]
    public string? CopyId { get; set; }

    [JsonPropertyName("build")]
    public string? BuildId { get; set; }

    [JsonPropertyName("buildKey")]
    public string? BuildKey { get; set; }

    [JsonPropertyName("own")]
    public bool OwnBuild { get; set; }

    [JsonPropertyName("round")]
    public string? Round { get; set; }

    [JsonPropertyName("count")]
    public int Count { get; set; }

    [JsonPropertyName("many")]
    public bool Many { get; set; }

    [JsonPropertyName("parentId")]
    public string? ParentId { get; set; }

    [JsonPropertyName("slotId")]
    public string? SlotId { get; set; }

    [JsonPropertyName("mergeCount")]
    public int? MergeCount { get; set; }

    [JsonPropertyName("x")]
    public int? X { get; set; }

    [JsonPropertyName("y")]
    public int? Y { get; set; }

    [JsonPropertyName("rotate")]
    public bool Rotate { get; set; }

    [JsonPropertyName("mergeId")]
    public string? MergeId { get; set; }

    // its own row in the main stash, never into a stack there: the client moves it on from there
    [JsonPropertyName("apart")]
    public bool Apart { get; set; }
}

// takes back one give that did not end the same in the client and here
public sealed record StashBack : BaseInteractionRequestData
{
    public const string Operation = "XicarusJeiBack";
    [JsonPropertyName("requestId")]
    public string? RequestId { get; set; }

    [JsonPropertyName("epoch")]
    public string? Epoch { get; set; }

    // the stack it was to go into. The client gets it as it is here
    [JsonPropertyName("mergeId")]
    public string? MergeId { get; set; }
}

// Two actions in the game's existing moving route. Receipts are a separate read-only lookup.
[Injectable(InjectionType.Transient, int.MaxValue, TypePriority = 400000)]
public sealed class StashEventRouter(StashTransactions tx)
    : ItemEventRouter(
    [
        new ItemRouteAction<StashWish>(
            StashWish.Operation,
            (url, pmc, wish, session, output, cancel) => new ValueTask<ItemEventRouterResponse>(tx.Handle(
                pmc,
                wish,
                session,
                output,
                cancel))),
        new ItemRouteAction<StashBack>(
            StashBack.Operation,
            (url, pmc, back, session, output, cancel) => new ValueTask<ItemEventRouterResponse>(tx.TakeBack(
                pmc,
                back,
                session,
                output)))
    ]);

[Injectable(InjectionType.Singleton)]
public sealed partial class StashTransactions(
    TemplateTable templates,
    GlobalTable globals,
    InventoryHelper inventory,
    BundleLoader bundles,
    ICloner cloner,
    ProfileHelper? profileHelper = null,
    ILogger<StashTransactions>? log = null)
{
    internal const string Off = "Giving is off on this server";
    readonly object gate = new();
    readonly HashSet<(MongoId, Guid)> committed = new();

    ModelFiles? files;
    ModelFiles Models
        => files ??= new(
            key => bundles.GetBundle(key)?.Size ?? 0,
            () => bundles.GetBundles().Where(b => b is { FileName: not null, Size: > 0 }).Select(b => b.FileName.Replace(
                '\\',
                '/')),
            ModelFiles.Beside(AppContext.BaseDirectory));
    internal ServerConfig Config { get; init; } = ServerConfig.Own;
    // the profile of a session. The tests have none on disk
    internal Func<MongoId, PmcData?>? Profiles { get; init; }

    PmcData? Pmc(MongoId session) => Profiles != null ? Profiles(session) : profileHelper?.GetPmcProfile(session);

    internal ItemEventRouterResponse Handle(
        PmcData pmc,
        StashWish w,
        MongoId session,
        ItemEventRouterResponse output,
        CancellationToken cancel)
    {
        lock (gate)
        {
            if (output.Warnings is { Count: > 0 })
                return output;
            bool current = w.Epoch == null || w.Epoch == epoch;
            bool track = ValidToken(w.RequestId, out var token) && !session.IsEmpty && current;
            Action commit;
            try
            {
                if (!current)
                    throw new StashRefusal("The server restarted. Try again");
                if (!Config.AllowGiving)
                    throw new StashRefusal(Off);
                if (!w.Cheats
                    || w.Action != StashWish.Operation
                    || w.FromOwner != null
                    || w.ToOwner != null
                    || w.ExtensionData is { Count: > 0 }
                    || !track)
                    throw StashRefusal.Fault("Invalid stash request");
                if (committed.Contains((session, token)) || Find(session, token) != null)
                    throw new StashRefusal("This was already handled");
                if (HistoryFull)
                    throw new StashRefusal("Restart the server to add more items");
                if (output.ProfileChanges?.GetValueOrDefault(session)?.Items is not { } delta
                    || delta.NewItems is not { Count: 0 }
                    || delta.ChangedItems is not { Count: 0 }
                    || delta.DeletedItems is not { Count: 0 })
                    throw new StashRefusal("One item at a time");
                cancel.ThrowIfCancellationRequested();
                if (w.Apart && w.ParentId != null && w.Epoch != epoch)
                    throw new StashRefusal("Reopen your stash and try again");
                if (w.ParentId != null && !ReferenceEquals(Pmc(session), pmc))
                    throw StashRefusal.Fault("Destination session changed");
                var bag = pmc.Inventory ?? throw StashRefusal.Fault("No inventory");
                var original = bag.Items ?? throw StashRefusal.Fault("No inventory");
                var before = original.Count;
                var plan = new StashPlan(
                    templates.Items,
                    globals.ItemPresets,
                    new HelperSizes(inventory),
                    cloner,
                    Models.Has,
                    id => StashBuildKey.Own(profileHelper?.GetFullProfile(session), pmc, id));
                var next = plan.Prepare(pmc, w);
                var was = plan.Changed.Select(c => cloner.Clone(original.Single(i => i?.Id == c.Id))
                    ?? throw StashRefusal.Fault("Cannot remember previous stack")).ToArray();
                var add = cloner.Clone(plan.Added) ?? throw StashRefusal.Fault("Cannot prepare new items");
                var change = cloner.Clone(plan.Changed) ?? throw StashRefusal.Fault("Cannot prepare stack changes");
                if (!ReferenceEquals(original, bag.Items) || before != bag.Items.Count || add.Count + change.Count == 0)
                    throw new StashRefusal("Stash changed. Try again");
                var fresh = add.Select(i => i.Template).Distinct().ToArray();
                var receipt = Accepted(session, token, add, change, was);
                // Compare the whole transaction on cancellation, including a direct click,
                // already-filled stacks and any overflow. Save the actual rows held by SPT.
                receipt.Transit = Shape(plan.Added.Concat(plan.Changed));
                receipt.Merge = w.MergeId;
                receipt.LegacyTransfer = w.Apart && w.ParentId == null;
                if (pmc.Encyclopedia is { } seen)
                    receipt.Learned = fresh.Where(id => !seen.ContainsKey(id)).ToArray();
                // Allocate the delegate and every payload before reserving a nonce. After
                // reservation only plain stock setters and the preallocated ring are touched.
                commit = () =>
                {
                    delta.NewItems = add;
                    delta.ChangedItems = change;
                    bag.Items = next;
                    if (pmc.Encyclopedia is { } known)
                        foreach (var id in fresh)
                            known.TryAdd(id, false);
                    Remember(receipt);
                };
                cancel.ThrowIfCancellationRequested();
                if (!committed.Add((session, token)))
                    throw new StashRefusal("This was already handled");
            }
            catch (Exception error)
            {
                string reason = error is StashRefusal
                    ? error.Message
                    : error is OperationCanceledException ? "Canceled" : Reasons.Item;
                Tell(error);
                if (track && !committed.Contains((session, token)) && Find(session, token) == null)
                    Decline(session, token, reason);
                (output.Warnings ??= []).Add(new Warning
                {
                    ErrorMessage = reason,
                    Code = reason.StartsWith("No room in stash", StringComparison.Ordinal)
                        ? BackendErrorCodes.NotEnoughSpace
                        : BackendErrorCodes.ItemsMissingFromStash
                });
                return output;
            }

            commit();
            return output;
        }
    }
}
