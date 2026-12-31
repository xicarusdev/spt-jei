using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Comfort.Common;
using Diz.Resources;
using UnityEngine;

namespace XicarusJei;

// which model files there are, the game's and those the mods bring. The large list is read on another thread
static class Files
{
    static Task<Bundles> reading;
    static Bundles all;
    static float patience;
    internal static Bundles All => all;

    internal static void Refresh()
    {
        if (all == null)
            return;
        all = null;
        patience = 0;
    }

    // false: still reading. Without a list everything counts as there
    internal static bool Ready()
    {
        if (all != null)
            return true;
        if (reading == null)
        {
            var f = Path.Combine(Application.streamingAssetsPath, "Windows", "Windows.json");
            reading = Task.Run(() => Bundles.Read(File.ReadAllBytes(f)));
        }

        if (!reading.IsCompleted)
            return false;
        if (!Singleton<IEasyAssets>.Instantiated)
            return false;
        if (patience == 0)
            patience = Time.realtimeSinceStartup + 20;
        Bundles bundles;
        try
        {
            bundles = reading.Result;
        }
        catch (Exception error)
        {
            Runner.Trouble("files", error.GetBaseException());
            return Give(new Bundles());
        }

        try
        {
            var bundleManifest = Singleton<IEasyAssets>.Instance.TryCast<EasyAssets>()?.Manifest;
            if (bundleManifest == null)
            {
                if (Time.realtimeSinceStartup < patience)
                    return false;
                throw new Exception("the game has no list of files");
            }

            var mods = 0;
            foreach (var name in bundleManifest.GetAllAssetBundles())
            {
                var crc = bundleManifest.GetAssetBundleCrc(name);
                if (bundles.Has(name) && bundles.Crc(name) == crc)
                    continue;
                bundles.Add(name, crc, bundleManifest.GetDirectDependencies(name));
                mods++;
            }

            Plugin.L.LogInfo($"{bundles.Count} model files, {mods} from mods");
        }
        catch (Exception error)
        {
            Runner.Trouble("files of mods", error);
            return Give(new Bundles());
        } // not the whole list: better none, or a mod's items would look as if they had no model

        return Give(bundles);
    }

    static bool Give(Bundles b)
    {
        b.SetMarks(Data.Browser.Links?.Data.BundleMarks);
        all = b;
        reading = null;
        return true;
    }

    internal static bool Has(string path) => all == null || all.Count == 0 || all.Has(path);

    // ---- memory that is still free in this PC, in MB ----
    [StructLayout(LayoutKind.Sequential)]
    struct Status
    {
        public uint Length, Load;
        public ulong Total, Free, A, B, C, D, E;
    }

    [DllImport("kernel32.dll")]
    static extern bool GlobalMemoryStatusEx(ref Status s);
    internal static long Total()
    {
        var status = new Status
        {
            Length = (uint)Marshal.SizeOf<Status>()
        };
        return GlobalMemoryStatusEx(ref status) ? (long)(status.Total >> 20) : 0;
    }

    internal static long Free()
    {
        var status = new Status
        {
            Length = (uint)Marshal.SizeOf<Status>()
        };
        return GlobalMemoryStatusEx(ref status) ? (long)(status.Free >> 20) : long.MaxValue;
    }
}
