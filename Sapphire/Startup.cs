using PrismLib.Bootstrap;
using UnityEngine;
using UnityModManagerNet;

namespace Sapphire
{
    // Entry point of the UMM build: UnityModManager and Celestine call Load when the game opens.
    // Both reload only a mod with an [EnableReloading] class (the menu's Reload button).
    [EnableReloading]
    internal static class Startup
    {
        internal static void Load(UnityModManager.ModEntry modEntry) {
            // First, before anything names a PrismLib.UI type: one copy loads per session, so
            // bring every mod folder's copy up to the newest.
            PrismBootstrap.SyncUi();
            var host = PrismModHost.Umm(modEntry.Info.Id, modEntry.Info.Version, modEntry.Path);
            host.Log = modEntry.Logger.Log;
            host.Warning = modEntry.Logger.Warning;
            host.Reload = () => ModReload.Request(modEntry);
            host.ImportUserFiles();
            MainClass.Setup(host);
            modEntry.OnToggle = (_, on) => { MainClass.SetEnabled(on); return true; };
            modEntry.OnGUI = _ =>
            {
                GUILayout.Label("Settings live in the in-game menu (" + PrismBridge.MenuKey.Shown + ").");
                if (GUILayout.Button("Open Settings", GUILayout.ExpandWidth(false)))
                    PrismBridge.ToggleMenu();
            };
            modEntry.OnSaveGUI = _ => MainClass.SaveSettings();
            modEntry.OnUnload = _ => { MainClass.Unload(); return true; };
        }
    }
}
