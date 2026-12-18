using System;
using System.Reflection;
using UnityEngine;
using UnityModManagerNet;

namespace Sapphire
{
    /* Reload from the mod's own menu. Celestine shows Prism mods as tiles that open their own
       menus, so its Reload button (on a mod's page) is out of reach; UMM's is in its IMGUI window.
       Both reload only a mod with an [EnableReloading] class, and the reload must start after the
       click's handler returns: it tears down the menu the click came from. */
    internal static class ModReload
    {
        internal const string Unsupported = "This loader can't reload mods. Restart the game instead.";

        // Null when a reload is on its way; otherwise why not, for the menu to show.
        internal static string Request(UnityModManager.ModEntry entry)
        {
            if (entry == null) return Unsupported;
            try
            {
                var celestine = CelestineMenu();
                if (celestine != null) return QueueOnCelestine(celestine, entry.Info.Id);

                // Native UMM: its own (internal) Reload, run from a frame of its own.
                var reload = typeof(UnityModManager.ModEntry).GetMethod("Reload",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                if (reload == null) return Unsupported;
                if (!entry.CanReload) return "Can't reload: UMM reloads only mods marked [EnableReloading]";
                new GameObject("ModReload").AddComponent<Runner>().Go = () => reload.Invoke(entry, null);
                return null;
            }
            catch (Exception e) { return "Reload failed: " + (e.InnerException ?? e).Message; }
        }

        private static Type CelestineMenu()
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetName().Name == "Celestine.Core") return a.GetType("Celestine.MenuBehaviour", false);
            return null;
        }

        /* The same path as Celestine's own Reload button (save, shut down, unpatch, load fresh, start).
           Celestine runs a queued reload at an IMGUI Layout event, but with its menu closed none comes
           (useGUILayout is off), so the next frame runs it here unless Celestine already has. */
        private static string QueueOnCelestine(Type menuType, string id)
        {
            const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
            var menu = UnityEngine.Object.FindObjectOfType(menuType);
            var pending = menuType.GetField("_reloadPending", F);
            var run = menuType.GetMethod("RunReload", F, null, Type.EmptyTypes, null);
            var session = menu != null ? menuType.GetField("_session", F)?.GetValue(menu) : null;
            var why = session?.GetType().GetMethod("WhyNotReloadable", new[] { typeof(string) });
            if (menu == null || pending == null || run == null || why == null) return Unsupported;
            if (why.Invoke(session, new object[] { id }) is string reason) return reason;
            pending.SetValue(menu, id);
            new GameObject("ModReload").AddComponent<Runner>().Go = () =>
            {
                if (menu != null && pending.GetValue(menu) != null) run.Invoke(menu, null);
            };
            return null;
        }

        private sealed class Runner : MonoBehaviour
        {
            internal Action Go;

            private void Update()
            {
                var go = Go;
                Go = null;
                Destroy(gameObject);
                try { go?.Invoke(); }
                catch (Exception e) { Debug.LogException(e); }
            }
        }
    }
}
