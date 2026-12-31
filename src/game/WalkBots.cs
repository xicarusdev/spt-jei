using System;
using System.Collections.Generic;
using Comfort.Common;
using UnityEngine;

namespace XicarusJei;

// Bots stay visible during the flight. Whatever goes wrong here, the flight goes on.
internal static class WalkBots
{
    static readonly WalkSight sight = new();
    static int tries;
    static float after;

    sealed class Game(ObservedCullingManager all) : ISightWorld
    {
        public bool Alive => all != null;
        public bool Baked { get => all.IsUsingGrid; set => all.IsUsingGrid = value; }

        public IEnumerable<(long id, object bot)> Bots()
        {
            var list = all._observedCullingObjects;
            for (int i = 0; i < (list?.Count ?? 0); i++)
                if (list[i] is { } bot)
                    yield return (bot.Pointer.ToInt64(), bot);
        }

        public bool Reads(object bot) => ((ObservedCullingObject)bot)._autocullingIsWorking;
        public void Write(object bot, bool baked) => ((ObservedCullingObject)bot).SetAutocullingWorkingStatus(baked);
    }

    internal static void Begin()
    {
        try
        {
            if (sight.Held)
                End();
            if (!Singleton<ObservedCullingManager>.Instantiated
                || Singleton<ObservedCullingManager>.Instance is not { } all
                || all == null)
                return;
            sight.Begin(new Game(all));
        }
        catch (Exception error)
        {
            Told("not switched", error);
        }
    }

    internal static void End()
    {
        try
        {
            if (sight.End()is { } line)
                Plugin.L.LogInfo("JEI noclip: " + line);
            tries = 0;
        }
        catch (Exception error)
        {
            after = Time.unscaledTime + .25f;
            if (++tries >= 4)
            {
                sight.Forget();
                tries = 0;
                Told("not put back", error);
            }
        }
    }

    // without a flight: another try, when the end did not work
    internal static void Rest()
    {
        if (tries > 0 && Time.unscaledTime >= after)
            End();
    }

    static void Told(string what, Exception ex)
        => Plugin.L.LogWarning("JEI noclip: bot culling "
            + what
            + ", "
            + ex.GetType().Name
            + " "
            + ex.Message.Split('\n')[0].Trim());
}
