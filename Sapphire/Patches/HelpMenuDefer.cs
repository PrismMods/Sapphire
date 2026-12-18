using System.Reflection;
using HarmonyLib;

namespace Sapphire
{
    /* scnEditor.Start builds the shortcut help panel (SetupHelpMenu: a row per shortcut) on every
       entry, and the first one in a session takes over a second (3.4.0, Korean). Only that panel
       reads what it builds, so it waits until the panel first opens: every way in goes through
       ShowShortcutsPanel(true). */
    internal static class HelpMenuDefer
    {
        private static bool _inStart;
        private static scnEditor _pending;
        private static readonly MethodInfo Setup = AccessTools.Method(typeof(scnEditor), "SetupHelpMenu");

        [HarmonyPatch(typeof(scnEditor), "Start")]
        private static class StartPatch
        {
            private static void Prefix() => _inStart = true;
            private static void Finalizer() => _inStart = false;
        }

        [HarmonyPatch(typeof(scnEditor), "SetupHelpMenu")]
        private static class SetupPatch
        {
            private static bool Prefix(scnEditor __instance)
            {
                if (!_inStart) return true;
                _pending = __instance;
                return false;
            }
        }

        [HarmonyPatch(typeof(scnEditor), nameof(scnEditor.ShowShortcutsPanel))]
        private static class ShowPatch
        {
            private static void Prefix(scnEditor __instance, bool show)
            {
                if (!show || _pending == null || _pending != __instance) return;
                _pending = null;
                Setup.Invoke(__instance, null);
            }
        }
    }
}
