using System;
using System.Collections.Generic;
using System.Linq;

namespace XicarusJei;

// The menu holds only values. No reference to the player, a character, a preset or a live magazine.
public sealed class RoundOption
{
    public string Id, Name, Caliber;
    public int Damage, Penetration;
}

public sealed class FillMenu
{
    public string Key, Unit, DefaultRound;
    public int Max;
    public bool IsAmmo;
    public readonly List<RoundOption> Rounds = new();

    internal void Finish()
    {
        DefaultRound = Rounds.FirstOrDefault()?.Id;
        var calibers = Rounds.Select(r => r.Caliber)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(c => c, StringComparer.Ordinal);
        Key = "ammo:" + string.Join("+", calibers);
        Rounds.Sort((a, b) =>
        {
            var order = string.CompareOrdinal(a.Caliber, b.Caliber);
            if (order == 0)
                order = b.Penetration.CompareTo(a.Penetration);
            if (order == 0)
                order = string.CompareOrdinal(a.Name, b.Name);
            return order == 0 ? string.CompareOrdinal(a.Id, b.Id) : order;
        });
    }
}

internal static class FillRules
{
    internal static int Amount(int count, int max)
    {
        if (max < 1 || count < 0 || count > max)
            throw new InvalidOperationException("Amount out of range");
        return count == 0 ? max : count;
    }

    internal static int Load(string round, int count, int max)
    {
        if (round != "")
            return Amount(count, max);
        if (count != 0)
            throw new InvalidOperationException("Empty means zero rounds");
        return 0;
    }

    internal static IEnumerable<int> Stacks(int rounds, int limit)
    {
        if (rounds < 0 || rounds > 4096 || limit < 1)
            throw new InvalidOperationException("Invalid ammunition capacity");
        while (rounds > 0)
        {
            int stack = Math.Min(limit, rounds);
            yield return stack;
            rounds -= stack;
        }
    }
}

// An exact copy cannot safely merge with its source, or land in one of the source's nested containers.
internal sealed class CopyOrigin
{
    readonly HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
    internal void Add(string id)
    {
        if (string.IsNullOrEmpty(id) || ids.Count >= 500 || !ids.Add(id))
            throw new InvalidOperationException("Invalid copy source");
    }

    internal bool Contains(string id) => !string.IsNullOrEmpty(id) && ids.Contains(id);
    internal bool Conflicts(string parent, string target, string occupant = null)
        => Contains(parent) || Contains(target) || Contains(occupant);
}

internal sealed class CopyIds
{
    readonly HashSet<string> all = new(StringComparer.OrdinalIgnoreCase);
    internal void Add(string id, int depth)
    {
        if (string.IsNullOrEmpty(id) || !all.Add(id))
            throw new InvalidOperationException("Repeated or invalid item ID");
        if (depth > 30 || all.Count > 1000)
            throw new InvalidOperationException("Too many items inside");
    }
}
