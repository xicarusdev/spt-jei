using System;
using System.Collections.Generic;

namespace XicarusJei;

// Presentation only. Never add hit zones, change action order or touch item art.
internal sealed class ControlFaces
{
    internal sealed class Face
    {
        internal Zone Hit;
        internal bool Top, Lit, Disabled;
        internal readonly List<Box> Parts = new();
    }

    internal readonly List<Face> All = new();
    internal readonly Dictionary<Box, Face> ByPart = new();
    internal readonly Dictionary<Zone, Face> ByZone = new();

    internal void Read(Canvas canvas)
    {
        All.Clear();
        ByPart.Clear();
        ByZone.Clear();
        foreach (var z in canvas.Zones)
        {
            if (z.Field || z.Entry != null || z.Click == null || z.Id is "menu fill" or "menu builds")
                continue;
            All.Add(new Face { Hit = z, Top = z.Id.StartsWith("menu", StringComparison.Ordinal) });
        }

        // Page arrows and detail filters with no results have no click action.
        foreach (var box in canvas.Boxes)
            if (box.Shape == Shape.Fill && box.Color == 0x12171A && box.H is 22 or 36)
                All.Add(new Face
                {
                    Disabled = true,
                    Top = box.Top,
                    Hit = new Zone { Id = "disabled", X = box.X, Y = box.Y, W = box.W, H = box.H }
                });
        foreach (var box in canvas.Boxes)
        {
            if (box.Shape is not (Shape.Icon or Shape.Text or Shape.Fill or Shape.Frame) || box.Over && !box.Top)
                continue;
            foreach (var face in All)
            {
                var z = face.Hit;
                if (box.Top != face.Top
                    || box.X < z.X - .05f
                    || box.Y < z.Y - .05f
                    || box.X + box.W > z.X + z.W + .05f
                    || box.Y + box.H > z.Y + z.H + .05f)
                    continue;
                if (box.Shape == Shape.Fill && box.Color is Look.On or Look.Gold or 0x718087 or 0x9AA8AE or 0x302D20)
                    face.Lit = true;
                if (z.Id == "star" && box.Shape == Shape.Icon && box.Color == Look.Gold)
                    face.Lit = true;
                face.Parts.Add(box);
                break;
            }
        }

        for (int i = All.Count - 1; i >= 0; i--)
        {
            var face = All[i];
            if (!face.Parts.Exists(b => b.Shape is Shape.Icon or Shape.Text))
            {
                All.RemoveAt(i);
                continue;
            }

            if (!face.Disabled)
                ByZone[face.Hit] = face;
            foreach (var box in face.Parts)
                ByPart[box] = face;
        }
    }
}
