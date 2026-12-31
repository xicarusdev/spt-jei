#nullable enable
using Microsoft.Extensions.Logging;
using System.Text.Json;
using System.Text.Json.Serialization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Utils;

namespace XicarusJei;

public sealed record ReceiptQuery : IRequestData
{
    [JsonPropertyName("epoch")]
    public string? Epoch { get; set; }

    [JsonPropertyName("requestId")]
    public string? RequestId { get; set; }

    // where these items are in the profile now
    [JsonPropertyName("look")]
    public string[]? Look { get; set; }
}

[Injectable]
public sealed class StashReceiptRouter(JsonUtil json, StashTransactions tx)
    : StaticRouter(json, [// SPT substitutes EmptyRequestData for a bodyless request. Treat it like a blank handshake.
new RouteAction(
    "/xicarus/jei/receipt",
    (url, query, session, output, cancel) => new ValueTask<object>(tx.ReadReceipt(
        session,
        (query as ReceiptQuery)?.RequestId,
        (query as ReceiptQuery)?.Look)),
    typeof(ReceiptQuery)), new RouteAction(
        "/xicarus/jei/settle",
        (url, query, session, output, cancel) => new ValueTask<object>(tx.Settle(session, query as ReceiptQuery)),
        typeof(ReceiptQuery))]);

public sealed partial class StashTransactions
{
    // Process-local, shared by the dispatcher and read-only static router.
    // Immutable snapshots avoid exposing live item references or later stack mutations.
    sealed record ReceiptRow(string id, string tpl, int count, string parentId, string slotId, int? x, int? y, bool rotate);
    sealed record Receipt(MongoId Session, Guid Token, string State, string Reason, ReceiptRow[] Rows)
    {
        // what taking it back needs: the new ids, and what the filled stacks held before
        internal MongoId[] Tree = [];
        internal ReceiptRow[] Parts = [];
        internal Item[] Was = [];
        internal bool Back;
        internal byte[] Transit = [];
        internal bool LegacyTransfer;
        internal string? Merge;
        internal MongoId[] Learned = [];

    }

    readonly Receipt? [] recent = new Receipt? [128];
    int cursor;
    static readonly string epoch = Guid.NewGuid().ToString("N");
    readonly HashSet<(MongoId, Guid)> refused = [];
    bool HistoryFull => committed.Count + refused.Count >= 65536;

    // Committed IDs outlive detailed receipts. A missing detail must never turn
    // a prior success into a negative acknowledgement. Refusals also outlive the ring.
    static Receipt NoGrant(MongoId session, Guid token) => new(session, token, "refused", "No item was added", []);
    Receipt? Decline(MongoId session, Guid token, string reason)
    {
        if (committed.Contains((session, token)))
            return null;
        if (HistoryFull)
            return NoGrant(session, token); // No more grants this boot.
        var receipt = new Receipt(session, token, "refused", reason, []);
        if (refused.Add((session, token)))
            Remember(receipt);
        return receipt;
    }

    // what the player is not told
    void Tell(Exception e)
    {
        if (e is OperationCanceledException or StashRefusal { Detail: null })
            return;
        if (e is StashRefusal { Detail: { } detail })
            log?.LogWarning("JEI: not added. {Reason}", detail);
        else
            log?.LogWarning(e, "JEI: not added");
    }

    Receipt? Find(MongoId session, Guid token)
    {
        foreach (var receipt in recent)
            if (receipt != null && receipt.Session == session && receipt.Token == token)
                return receipt;
        return refused.Contains((session, token)) ? NoGrant(session, token) : null;
    }

    void Remember(Receipt r)
    {
        recent[cursor] = r;
        cursor = (cursor + 1) % recent.Length;
    }

    static bool ValidToken(string? id, out Guid token)
    {
        token = default;
        return id is { Length: 32 } && Guid.TryParseExact(id, "N", out token) && token != Guid.Empty;
    }

    internal string ReadReceipt(MongoId session, string? id, string[]? look = null)
    {
        Receipt? found = null;
        ReceiptRow[]? now = look is { Length: > 0 and <= 8 } && !session.IsEmpty ? Look(session, look) : null;
        if (ValidToken(id, out var token))
        {
            if (!session.IsEmpty)
                lock (gate)
                    found = Find(session, token);
        }
        else
            id = "";
        return Reply(id, found, now);
    }

    // null: cannot be told. An item that is not there has no row
    ReceiptRow[]? Look(MongoId session, string[] look)
    {
        try
        {
            lock (gate)
            {
                if (Pmc(session)?.Inventory?.Items is not { } all)
                    return null;
                return all.Where(i => i != null && look.Contains(i.Id.ToString(), StringComparer.OrdinalIgnoreCase)).Select(Seen).ToArray();
            }
        }
        catch
        {
            return null;
        }
    }

    static ReceiptRow Seen(Item i)
    {
        var at = i.Location?.Value as ItemLocation;
        var amount = i.Upd?.StackObjectsCount ?? 1;
        return new(
            i.Id.ToString(),
            i.Template.ToString(),
            amount is >= 1 and <= int.MaxValue ? (int)amount : 0,
            i.ParentId ?? "",
            i.SlotId ?? "",
            at?.X,
            at?.Y,
            at?.R == ItemRotation.Vertical);
    }

    // Compare complete rows, including ammo, attachments, resource amounts and wear.
    static byte[] Shape(IEnumerable<Item> items)
        => System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(items.OrderBy(
            i => i.Id.ToString(),
            StringComparer.Ordinal).ToArray()));

    // A native deletion in the reply removes the corresponding tree on the client too.
    // A receipt can be rolled back only once, never across profiles or sessions.
    internal ItemEventRouterResponse TakeBack(PmcData pmc, StashBack w, MongoId session, ItemEventRouterResponse output)
    {
        lock (gate)
        {
            if (output.Warnings is { Count: > 0 })
                return output;
            try
            {
                if (session.IsEmpty
                    || w.Epoch != epoch
                    || w.Action != StashBack.Operation
                    || w.FromOwner != null
                    || w.ToOwner != null
                    || w.ExtensionData is { Count: > 0 }
                    || !ReferenceEquals(Pmc(session), pmc)
                    || !ValidToken(w.RequestId, out var token)
                    || Find(session, token)is not { State: "ok", Back: false } given)
                    throw new StashRefusal("Nothing to take back");
                if (output.ProfileChanges?.GetValueOrDefault(session)?.Items is not { NewItems.Count: 0, ChangedItems.Count: 0, DeletedItems.Count: 0 } delta)
                    throw new StashRefusal("One item at a time");
                var all = pmc.Inventory?.Items ?? throw StashRefusal.Fault("No inventory");
                var mine = given.Tree.Select(i => i.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (all.Any(i => i?.ParentId is { } text && mine.Contains(text) && !mine.Contains(i.Id.ToString())))
                    throw new StashRefusal("Something else is in it");
                var touched = given.Tree.Concat(given.Was.Select(row => row.Id)).ToHashSet();
                if ((!given.LegacyTransfer && w.MergeId != given.Merge)
                    || !given.Transit.AsSpan().SequenceEqual(Shape(all.Where(i => i != null && touched.Contains(i.Id)))))
                    throw new StashRefusal("This item changed after delivery");
                var next = all.Where(i => i == null || !mine.Contains(i.Id.ToString())).ToList();
                var change = new List<Item>();
                foreach (var previous in given.Was)
                {
                    var at = next.FindIndex(i => i?.Id == previous.Id);
                    if (at < 0)
                        throw new StashRefusal("Stack moved after delivery");
                    next[at] = cloner.Clone(previous) ?? throw new StashRefusal("Cannot restore previous stack");
                }

                foreach (var id in given.Was.Select(x => x.Id.ToString()).Append(w.MergeId).Distinct())
                    if (id != null && next.Find(i => i?.Id.ToString() == id)is { } stack)
                    {
                        var update = cloner.Clone(stack) ?? throw StashRefusal.Fault("Cannot prepare stack changes");
                        // A missing count denotes a single item. The native ChangedItems
                        // updater needs the explicit number. Keep the stored row untouched.
                        (update.Upd ??= new()).StackObjectsCount ??= 1;
                        change.Add(update);
                    }

                var forget = given.Learned.Where(tpl => !next.Any(i => i?.Template == tpl)).ToArray();
                delta.ChangedItems = change;
                if (given.Tree.Length > 0)
                    delta.DeletedItems = [new DeletedItem
                    {
                        Id = given.Tree[0]
                    }

                    ];
                pmc.Inventory.Items = next;
                if (pmc.Encyclopedia is { } seen)
                    foreach (var tpl in forget)
                        if (seen.TryGetValue(tpl, out var known) && known == false)
                            seen.Remove(tpl);
                given.Back = true;
            }
            catch (Exception error)
            {
                Tell(error);
                (output.Warnings ??= []).Add(new Warning
                {
                    ErrorMessage = error is StashRefusal { Detail: null } ? error.Message : "Cannot take it back",
                    Code = BackendErrorCodes.ItemsMissingFromStash
                });
            }

            return output;
        }
    }

    // POST only. A timeout is settled by winning the same lock as the item event.
    // No inventory operations, no retry, no reservation across boots or sessions.
    internal string Settle(MongoId session, ReceiptQuery? query)
    {
        if (!ValidToken(query?.RequestId, out var token))
            return Reply("", null);
        var id = query!.RequestId!;
        if (session.IsEmpty || query.Epoch != epoch)
            return Reply(id, null);
        Receipt? found;
        lock (gate)
        {
            try
            {
                if (profileHelper?.IsPlayer(session) != true || profileHelper.GetPmcProfile(session) == null)
                    return Reply(id, null);
            }
            catch
            {
                return Reply(id, null);
            }

            found = Find(session, token) ?? Decline(session, token, "No item was added");
        }

        return Reply(id, found);
    }

    string Reply(string? id, Receipt? found, ReceiptRow[]? now = null)
    {
        return JsonSerializer.Serialize(new
        {
            v = 1,
            builds = 1,
            placement = 2,
            settle = 1,
            containers = 1,
            giving = Config.AllowGiving,
            epoch,
            requestId = id,
            state = found?.Back == true ? "refused" : found?.State ?? "unknown",
            reason = found?.Back == true ? "Delivery reversed" : found?.Reason ?? "",
            rows = found?.Back == true ? Array.Empty<ReceiptRow>() : found?.Rows ?? Array.Empty<ReceiptRow>(),
            parts = found?.Back == true ? Array.Empty<ReceiptRow>() : found?.Parts ?? Array.Empty<ReceiptRow>(),
            now
        });
    }

    static Receipt Accepted(MongoId session, Guid token, List<Item> added, List<Item> changed, Item[] was)
    {
        static ReceiptRow Row(Item i)
        {
            var amount = i.Upd?.StackObjectsCount ?? 1;
            if (!(amount >= 1 && amount <= int.MaxValue && amount == Math.Truncate(amount)))
                throw new StashRefusal("Invalid final stack");
            if (i.ParentId is not { Length: 24 } parent || i.SlotId is not { Length: > 0 } slot)
                throw new StashRefusal("No final destination");
            var location = i.Location?.Value as ItemLocation;
            return new(
                i.Id.ToString(),
                i.Template.ToString(),
                (int)amount,
                parent,
                slot,
                location?.X,
                location?.Y,
                location?.R == ItemRotation.Vertical);
        }

        // StashPlan adds a single complete tree in preorder. Its first row is the root.
        var rows = new ReceiptRow[(added.Count == 0 ? 0 : 1) + changed.Count];
        int i = 0;
        if (added.Count > 0)
            rows[i++] = Row(added[0]);
        foreach (var item in changed)
            rows[i++] = Row(item);
        return new(session, token, "ok", "", rows)
        {
            Tree = added.Select(a => a.Id).ToArray(),
            Parts = added.Skip(1).Select(Row).ToArray(),
            Was = was
        };
    }
}
