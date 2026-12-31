#nullable disable
// The browser's core knows entries, sources and actions, never what an entry is. No game or Unity type in this folder.
using System;
using System.Collections.Generic;
using System.Linq;

namespace XicarusJei;

// one thing in the list: an item now, a prop or an enemy later
public sealed class Entry
{
    public string Kind = "item"; // which source it came from
    public string Id; // the source's own id, for items the template id
    public string Name = "", Short = "";
    public string Group = ""; // which button of the column on the left it belongs to
    public string PresetNames = "";
    // its names in English where the game speaks another language, on a line each
    public string Other = "";
    // the classes of the game above it, nearest first. Null: not known
    public string[] Up;
    public string Category = ""; // readable path, outermost first: "Weapons / Assault rifles"
    public string Mod = ""; // empty: the game itself
    public int Wide, High;
    public float Weight;
    public long Price; // handbook price in roubles, 0: none
    // what one costs on the flea market in roubles, 0: not known. For a gun its standard build, all parts added up
    public long Flea;
    public bool Sum;
    // the trader who gives the most for it, and how much
    public string Buyer;
    public long Sell;
    // others offer it on the flea market, it can be sold there
    public bool Offered;
    public bool CanSell = true;
    public int Cells => (int)Math.Clamp((long)Wide * High, 1, int.MaxValue);
    public long PerCell => Flea / Cells;

    // the templates of a standard build with all its parts, itself first. Null: only itself
    public string[] Parts;
    // background color, as in the game
    public uint Tint = 0x1D1D1D;
    // it has no model that could be loaded: only to look up
    public bool Broken;
    public int Order; // place within the source, lower first
    public string BuildId, BuildKey, Art, Reason;
    public bool OwnBuild;
    public string Image => Art ?? Id;
    public string Key => BuildId == null ? Kind + ":" + Id : (OwnBuild ? "mine:" : "preset:") + BuildId;

    // what the search compares, made once
    string plain, tight, category;
    internal string Plain
        => plain ??= Text.Fold(Name)
            + "\n"
            + Text.Fold(Short)
            + (string.IsNullOrEmpty(PresetNames) ? "" : "\n" + Text.Fold(PresetNames))
            + (string.IsNullOrEmpty(Other) ? "" : "\n" + Text.Fold(Other));
    internal string Tight
        => tight ??= Text.Tight(Name)
            + "\n"
            + Text.Tight(Short)
            + (string.IsNullOrEmpty(PresetNames) ? "" : "\n" + Text.Tight(PresetNames))
            + (string.IsNullOrEmpty(Other) ? "" : "\n" + string.Join("\n", Other.Split('\n').Select(Text.Tight)));

    // all of it now, so that nobody waits for it later
    internal void Warm()
    {
        _ = Plain;
        _ = Tight;
        _ = CategoryKey;
    }

    internal string CategoryKey => category ??= Text.Fold(Category);
}

// lists entries. Load is called again and again with a time budget until it returns true, so that no frame is held up
public interface ISource
{
    string Kind { get; }

    bool Load(Func<bool> timeLeft, List<Entry> into);
}

public readonly struct Outcome
{
    public readonly bool Ok;
    public readonly string Text;
    public Outcome(bool ok, string text)
    {
        Ok = ok;
        Text = text;
    }
}

// does something with an entry: give now, place and spawn later
public interface IAction
{
    string Id { get; }

    bool Takes(Entry entry);
    // null: possible now, else why not
    string Blocked();
    void Run(Wish wish, Action<Outcome> done);
    // the same, but it hangs on the pointer until it is let go somewhere
    void Drag(Wish wish, Action<Outcome> done);
}

// what is to be made. Every way of giving (click, button, menu, drag, a copy) hands over one of these and nothing else
public sealed class Wish
{
    public string Id, Name;
    // a full stack, else one. Ammo always comes by the stack
    public bool Many;
    // what a magazine or a gun is filled with. Null: the usual round, empty: nothing
    public string Round;
    // how many in the stack or in the magazine. 0: the usual number
    public int Count;
    // an item that is there already: a copy of it with all that is in it, instead of a new one
    public object Copy;
    // on the pointer it stays there until a click, else until the button is let go
    public bool Placed;
    public bool Quick, Equip;
    public string BuildId, BuildKey;
    public bool OwnBuild;
}
