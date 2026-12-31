#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace XicarusJei;

internal sealed partial class FillPanel
{
    internal Func<Entry, FillMenu> Variant { get; set; }

    int buildFirst, buildRows, buildCount;
    void ReadSelection(Entry e, Wish wish)
    {
        if (e.BuildId == null)
            return;
        wish.BuildId = e.BuildId;
        wish.BuildKey = e.BuildKey;
        wish.OwnBuild = e.OwnBuild;
    }

    internal void RollBuilds(int step) => RollBuildsTo(buildFirst + step);
    void RollBuildsTo(float to)
    {
        if (browser.Menu.entry == null)
            return;
        int n = (int)Math.Clamp(MathF.Round(to), 0, Math.Max(0, buildCount - buildRows));
        if (n == buildFirst)
            return;
        buildFirst = n;
        browser.Touch();
    }

    // Attached to the existing load panel. All tile actions go through the normal
    // browser grip, so holding, clicking and middle-clicking keep identical semantics.
    void BuildList(
        Canvas c,
        Entry root,
        float left,
        float y,
        float width,
        float height,
        List<(string icon, string name, Action run)> actions)
    {
        var builds = browser.BuildTiles.For(root.Id);
        const int gap = 3;
        const int head = 34, foot = 38;
        int rows = Math.Clamp((int)((height - head - foot) / 57), 1, 6);
        float line = (height - head - foot) / rows;
        buildRows = rows;
        buildCount = builds.Count;
        buildFirst = Math.Clamp(buildFirst, 0, Math.Max(0, buildCount - rows));
        bool longer = buildCount > rows;
        c.Panel(left, y, width, height, 0x0B0E10, 1, Look.Line);
        c.Touch("menu builds", left, y, width, height, () => Finish());
        c.Add(Shape.Fill, left + 1, y + 1, width - 2, head - 1, Look.Side);
        c.Words("PRESETS", left + 9, y, width - 85, head, 14, Look.Bright, 0, true);
        c.Words(builds.Count.ToString(), left + width - 53, y, 42, head, 13, Look.Pale, 2);
        float body = y + head;
        if (builds.Count == 0)
            c.Words("No presets", left + 6, body, width - 12, line, 14, Look.Pale, 1);
        for (int i = 0; i < rows && i + buildFirst < builds.Count; ++i)
        {
            var variant = builds[i + buildFirst];
            float ty = body + line * i, tw = width - 2 * gap - (longer ? 12 : 0), th = line - gap;
            bool selected = variant.Key == root.Key;
            c.Panel(left + gap, ty + 2, tw, th, selected ? 0x263139u : Look.Row, 1, selected ? Look.On : Look.RowLine);
            var box = c.Add(Shape.Item, left + 8, ty + 6, 78, th - 9, Look.Off);
            box.Text = "gun";
            box.Id = variant.Image;
            if (variant.Broken)
                box.Alpha = .26f;
            var label = c.Words(
                variant.Short,
                left + 91,
                ty + 3,
                tw - 92,
                th / 2 + 4,
                13.5f,
                variant.Broken ? Look.Pale : Look.Bright,
                0,
                true);
            label.Edge = true;
            string caption = variant.Broken
                ? variant.Reason
                : variant.OwnBuild ? "My build" : variant.Mod.Length > 0 ? variant.Mod : "Tarkov";
            // a reason is longer than a name of a mod, it may take two lines
            if (variant.Broken)
                c.Words(caption, left + 91, ty + th / 2 - 1, tw - 92, th / 2 + 1, 11, 0xEDAE94u).Wrap = true;
            else
                c.Words(caption, left + 91, ty + th / 2 + 1, tw - 92, th / 2 - 1, 12, variant.OwnBuild ? Look.Gold : Look.Pale);
            c.Touch("menu builds row " + i, left + gap, ty + 2, tw, th, () =>
            {
                if (variant.Broken)
                {
                    browser.Say(false, variant.Reason);
                    return;
                }

                Finish();
                browser.CloseMenu();
                browser.ClickBuild(variant);
            }, null, variant);
        }

        if (longer)
            c.Slider(
                "menu builds bar",
                left + width - 13,
                body + 2,
                10,
                rows * line - 4,
                rows,
                buildCount,
                buildFirst,
                RollBuildsTo);
        // Six compact shortcuts keep the existing menu actions available with no overlap.
        int count = actions.Count;
        float bw = (width - 6) / Math.Max(1, count);
        for (int i = 0; i < count; i++)
        {
            var action = actions[i];
            float bx = left + 3 + bw * i, by = y + height - foot + 2;
            c.Panel(bx, by, bw - 1, 32, Look.Button, 1, Look.ButtonLine);
            c.Icon(action.icon, bx, by, bw - 1, 32, 16, Look.Text);
            c.Touch("menu builds action " + i, bx, by, bw - 1, 32, () =>
            {
                if (browser.Menu.entry != root)
                    return;
                Finish();
                browser.CloseMenu();
                action.run();
            }, action.name);
        }
    }
}
