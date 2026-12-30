#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace XicarusJei;

public sealed class Entry
{
    public string Kind = "item";
    public string Id;
    public string Name = "", Short = "";
    public string Group = "";
    public string PresetNames = "";
    public string Other = "";
    public string[] Up;
    public string Category = "";
    public string Mod = "";
    public int Wide, High; public float Weight;
    public long Price;
    public long Flea; public bool Sum;
    public string Buyer; public long Sell;
    public bool Offered; public bool CanSell = true;
    public int Cells => (int)Math.Clamp((long)Wide * High,1,int.MaxValue); public long PerCell => Flea / Cells;
    public string[] Parts;
    public uint Tint = 0x1D1D1D;
    public bool Broken;
    public int Order;
    public string BuildId, BuildKey, Art, Reason;
    public bool OwnBuild;
    public string Image => Art ?? Id;
    public string Key => BuildId==null ? Kind + ":" + Id : (OwnBuild?"mine:":"preset:")+BuildId;

    string plain, tight, category;
    internal string Plain => plain ??= Text.Fold(Name) + "\n" + Text.Fold(Short) + (string.IsNullOrEmpty(PresetNames) ? "" : "\n"+Text.Fold(PresetNames)) + (string.IsNullOrEmpty(Other) ? "" : "\n"+Text.Fold(Other));
    internal string Tight => tight ??= Text.Tight(Name) + "\n" + Text.Tight(Short) + (string.IsNullOrEmpty(PresetNames) ? "" : "\n"+Text.Tight(PresetNames)) + (string.IsNullOrEmpty(Other) ? "" : "\n"+string.Join("\n",Other.Split('\n').Select(Text.Tight)));
    internal void Warm() { _ = Plain; _ = Tight; _ = CategoryKey; }
    internal string CategoryKey => category ??= Text.Fold(Category);
}

public interface ISource
{
    string Kind { get; }
    bool Load(Func<bool> timeLeft, List<Entry> into);
}

public readonly struct Outcome
{
    public readonly bool Ok; public readonly string Text;
    public Outcome(bool ok, string text) { Ok = ok; Text = text; }
}

public interface IAction
{
    string Id { get; }
    bool Takes(Entry entry);
    string Blocked();
    void Run(Wish wish, Action<Outcome> done);
    void Drag(Wish wish, Action<Outcome> done);
}

public sealed class Wish
{
    public string Id, Name;
    public bool Many;
    public string Round;
    public int Count;
    public object Copy;
    public bool Placed;
    public bool Quick, Equip;
    public string BuildId, BuildKey;
    public bool OwnBuild;
}
