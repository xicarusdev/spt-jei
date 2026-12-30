using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Comfort.Common;
using Diz.Resources;
using UnityEngine;

namespace XicarusJei;

static class Files
{
    static Task<Bundles> reading; static Bundles all; static float patience;
    internal static Bundles All => all;
    internal static void Refresh()
    {
        if(all==null) return;
        all=null; patience=0;
    }
    internal static bool Ready()
    {
        if (all != null) return true;
        if (reading == null) { var f = Path.Combine(Application.streamingAssetsPath, "Windows", "Windows.json"); reading = Task.Run(() => Bundles.Read(File.ReadAllBytes(f))); }
        if (!reading.IsCompleted) return false;
        if (!Singleton<IEasyAssets>.Instantiated) return false; if (patience == 0) patience = Time.realtimeSinceStartup + 20;
        Bundles b; try { b = reading.Result; } catch (Exception e) { Runner.Trouble("files", e.GetBaseException()); return Give(new Bundles()); }
        try
        {
            var m = Singleton<IEasyAssets>.Instance.TryCast<EasyAssets>()?.Manifest; if (m == null) { if (Time.realtimeSinceStartup < patience) return false; throw new Exception("the game has no list of files"); }
            var mods = 0; foreach (var name in m.GetAllAssetBundles()) { var crc = m.GetAssetBundleCrc(name); if (b.Has(name) && b.Crc(name) == crc) continue; b.Add(name, crc, m.GetDirectDependencies(name)); mods++; } Plugin.L.LogInfo($"{b.Count} model files, {mods} from mods");
        }
        catch (Exception e) { Runner.Trouble("files of mods", e); return Give(new Bundles()); }
        return Give(b);
    }
    static bool Give(Bundles b) { b.SetMarks(Data.Browser.Links?.Data.BundleMarks); all = b; reading = null; return true; }
    internal static bool Has(string path) => all == null || all.Count == 0 || all.Has(path);

    [StructLayout(LayoutKind.Sequential)] struct Status { public uint Length, Load; public ulong Total, Free, A, B, C, D, E; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Status s);
    internal static long Total() { var s = new Status { Length = (uint)Marshal.SizeOf<Status>() }; return GlobalMemoryStatusEx(ref s) ? (long)(s.Total >> 20) : 0; }
    internal static long Free() { var s = new Status { Length = (uint)Marshal.SizeOf<Status>() }; return GlobalMemoryStatusEx(ref s) ? (long)(s.Free >> 20) : long.MaxValue; }
}
