using HarmonyLib;

namespace Sapphire
{
    /* While a multitrack is swapped in as the level, nothing may save it or leave with it: every
       save and every exit (CheckUnsavedChanges fronts quit, menu, open recent, calibration…)
       swaps back to the main level first, so the main level is what is saved or prompted for.
       Autosave is skipped instead: swapping out every few minutes would yank the user out. */
    internal static class MultitrackSwapPatches
    {
        private static void Out() { try { if (MultitrackSwap.Active) MultitrackSwap.Leave(true); } catch { } }

        [HarmonyPatch(typeof(scnEditor), nameof(scnEditor.SaveLevel))]
        private static class SavePatch { private static void Prefix() => Out(); }

        [HarmonyPatch(typeof(scnEditor), nameof(scnEditor.SaveLevelAs))]
        private static class SaveAsPatch { private static void Prefix() => Out(); }

        [HarmonyPatch(typeof(scnEditor), nameof(scnEditor.CheckUnsavedChanges))]
        private static class ExitPatch { private static void Prefix() => Out(); }

        [HarmonyPatch(typeof(scnEditor), "OpenLevelCo")]
        private static class OpenPatch { private static void Prefix() => Out(); }

        [HarmonyPatch(typeof(scnEditor), nameof(scnEditor.NewLevel))]
        private static class NewPatch { private static void Prefix() => Out(); }

        [HarmonyPatch(typeof(scnEditor), "SaveBackup")]
        private static class BackupPatch { private static bool Prefix() => !MultitrackSwap.Active; }
    }
}
