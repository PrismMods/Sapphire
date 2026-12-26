using System;
using System.Collections.Generic;
using HarmonyLib;

namespace Sapphire
{
    // HoldLock on the game's play loop, in the editor and in a level played from the menu.
    internal static class HoldLockPatches
    {
        private static readonly HoldLock Lock = new HoldLock();
        private static readonly List<AnyKeyCode> Down = new List<AnyKeyCode>();
        private static readonly List<object> Held = new List<object>();
        private static Func<scrPlayer, double> _margin;   // the hold completion from which letting go is a hit

        // Every start and restart comes through here, after the editor's hit sync.
        [HarmonyPatch(typeof(scrController), nameof(scrController.Start_Rewind))]
        private static class LoadPatch
        {
            private static void Postfix()
            {
                var marks = new List<InsertMarker>();
                try
                {
                    if (_margin == null)
                        _margin = (Func<scrPlayer, double>)Delegate.CreateDelegate(typeof(Func<scrPlayer, double>),
                            AccessTools.PropertyGetter(typeof(scrPlayer), "_holdMargin"));
                    var game = scnGame.instance;
                    if (game != null && game.levelData != null)
                        foreach (var e in game.levelData.levelEvents)
                        {
                            var m = MultitrackInsertWriter.Marker(e);
                            if (m != null) marks.Add(m);
                        }
                }
                catch (Exception ex) { marks.Clear(); SapphireLog.Log("Hold lock off for this run: " + ex); }
                Lock.Load(marks);
            }
        }

        [HarmonyPatch(typeof(scrPlayer), nameof(scrPlayer.Simulated_PlayerControl_Update))]
        private static class StepPatch
        {
            private static void Postfix(scrPlayer __instance)
            {
                var c = ADOBase.controller;
                if (!__instance.alive || c == null || c.paused || scrController.coopMode) return;
                var f = __instance.currFloor;
                if (f == null) return;
                var at = Lock.At(f.seqID);
                if (at == null) { Lock.Reset(); return; }

                Down.Clear(); Held.Clear();
                RDInput.GetMainHeldKeys(Down);
                foreach (var k in Down) Held.Add(k.value);
                bool ending = f.seqID == at.Head + at.Added && f.holdCompletion >= _margin(__instance);
                bool off = __instance.auto || c.benchmarkMode || !c.requireHolding || !c.gameworld;
                if (Lock.Step(f.seqID, GCS.checkpointNum, off, ending, f.nextfloor == null || !f.nextfloor.auto, Held))
                    __instance.Die();
            }
        }
    }
}
