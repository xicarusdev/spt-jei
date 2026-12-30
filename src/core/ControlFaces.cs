using System;
using System.Collections.Generic;
namespace XicarusJei;

internal sealed class ControlFaces
{
    internal sealed class Face
    {
        internal Zone Hit;
        internal bool Top, Lit, Disabled;
        internal readonly List<Box> Parts = new();
    }
    internal readonly List<Face> All = new();
    internal readonly Dictionary<Box,Face> ByPart = new();
    internal readonly Dictionary<Zone,Face> ByZone = new();

    internal void Read(Canvas canvas)
    {
        All.Clear(); ByPart.Clear(); ByZone.Clear();
        foreach (var z in canvas.Zones)
        {
            if (z.Field || z.Entry != null || z.Click == null || z.Id is "menu fill" or "menu builds") continue;
            All.Add(new Face { Hit=z, Top=z.Id.StartsWith("menu", StringComparison.Ordinal) });
        }
        foreach (var b in canvas.Boxes)
            if (b.Shape==Shape.Fill && b.Color==0x12171A && b.H is 22 or 36)
                All.Add(new Face { Disabled=true, Top=b.Top, Hit=new Zone { Id="disabled", X=b.X,Y=b.Y,W=b.W,H=b.H } });
        foreach (var b in canvas.Boxes)
        {
            if (b.Shape is not (Shape.Icon or Shape.Text or Shape.Fill or Shape.Frame) || b.Over && !b.Top) continue;
            foreach (var f in All)
            {
                var z=f.Hit;
                if (b.Top!=f.Top || b.X<z.X-.05f || b.Y<z.Y-.05f ||
                    b.X+b.W>z.X+z.W+.05f || b.Y+b.H>z.Y+z.H+.05f) continue;
                if (b.Shape==Shape.Fill && b.Color is Look.On or Look.Gold or 0x718087 or 0x9AA8AE or 0x302D20) f.Lit=true;
                if (z.Id=="star" && b.Shape==Shape.Icon && b.Color==Look.Gold) f.Lit=true;
                f.Parts.Add(b);
                break;
            }
        }
        for (int i=All.Count-1;i>=0;i--)
        {
            var f=All[i];
            if (!f.Parts.Exists(b=>b.Shape is Shape.Icon or Shape.Text)) { All.RemoveAt(i); continue; }
            if (!f.Disabled) ByZone[f.Hit]=f;
            foreach(var b in f.Parts) ByPart[b]=f;
        }
    }
}
