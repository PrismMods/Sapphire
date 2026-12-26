using System;

namespace Sapphire.UI
{
    /* PrismLib.UI's loading screen, as Sapphire's own loading (DecorationPreload) drives it. PrismGate patches and
       ticks it and PrismBridge copies its switches in. Another mod's older PrismLib.UI, loaded first, has none: nothing
       shows. Its type is named only inside the lambdas, so that miss lands in Door's catch. */
    internal static class LoadBar
    {
        private static bool _gone;

        internal static bool Up
        {
            get { bool up = false; Door(() => up = PrismLib.UI.Toolkit.LoadBar.Up); return up; }
        }

        internal static void Show(string level) => Door(() => PrismLib.UI.Toolkit.LoadBar.Show(level));
        internal static void Status(string text) => Door(() => PrismLib.UI.Toolkit.LoadBar.Status(text));

        // Before PrismGate's tick of the frame: the screen stays while decorations load.
        internal static void Tick() => Door(() => PrismLib.UI.Toolkit.LoadBar.Hold = DecorationPreload.Busy);

        private static void Door(Action door)
        {
            if (_gone) return;
            try { door(); } catch (Exception) { _gone = true; }
        }
    }
}
