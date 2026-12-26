using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using PrismLib.UI.Toolkit;

namespace PrismLib.Bootstrap
{
    /// <summary>
    /// PrismLib.UI's InputGate (keys, wheel and the game's mouse reads withheld while a Prism window is
    /// open), FontFix, WindowSizes (16:9 and custom sizes in the game's resolution setting) and LoadBar
    /// (the loading screen, ticked here too) work only once some mod applies their patches with its own Harmony; PrismLib.UI has none. One install per process, whoever comes first. Copy this file into the mod unchanged,
    /// beside PrismBootstrap.cs, and call Tick every frame and Shutdown when the mod switches off.
    /// </summary>
    internal static class PrismGate
    {
        private static HarmonyLib.Harmony _harmony;   // qualified: MelonLoader also has a "Harmony" namespace
        // Cached once: a method group passed every frame would allocate a delegate per call on older compilers.
        private static readonly Action<MethodBase, MethodInfo, string> PatchOne = Patch;
        private static bool _noSizes;   // the loaded PrismLib.UI (another mod's older copy) has no WindowSizes
        private static bool _noBar;     // nor LoadBar

        /// <param name="owner">The mod's name, as InputGate and FontFix record who installed them.</param>
        /// <param name="harmonyId">The Harmony id that owns the patches (unpatching that id removes them).</param>
        internal static void Tick(string owner, string harmonyId)
        {
            if (_harmony == null) _harmony = new HarmonyLib.Harmony(harmonyId);
            InputGate.EnsureInstalled(owner, PatchOne);
            FontFix.EnsureInstalled(owner, PatchOne);
            if (!_noSizes) try { InstallSizes(owner); } catch (Exception) { _noSizes = true; }
            if (!_noBar) try { TickBar(owner); } catch (Exception) { _noBar = true; }
        }

        // Named only here: in Tick itself, a copy without the type would take the others down with it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void InstallSizes(string owner) { WindowSizes.EnsureInstalled(owner, PatchOne); }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void UninstallSizes(string owner) { WindowSizes.Uninstalled(owner); }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TickBar(string owner) { LoadBar.EnsureInstalled(owner, PatchOne); LoadBar.Tick(); }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void UninstallBar(string owner) { LoadBar.Uninstalled(owner); }

        // The patches go too: the next EnsureInstalled, from any mod, patches everything again, and Harmony
        // would run both sets. Per method, since Harmony and HarmonyX name their unpatch-all differently.
        internal static void Shutdown(string owner)
        {
            if (_harmony != null)
                foreach (MethodBase m in new List<MethodBase>(_harmony.GetPatchedMethods()))
                    try { _harmony.Unpatch(m, HarmonyPatchType.All, _harmony.Id); }
                    catch (Exception) { }   // one stubborn method must not stop the rest of a shutdown
            InputGate.Uninstalled(owner);
            FontFix.Uninstalled(owner);
            if (!_noSizes) try { UninstallSizes(owner); } catch (Exception) { _noSizes = true; }
            if (!_noBar) try { UninstallBar(owner); } catch (Exception) { _noBar = true; }
        }

        // PrismLib.UI says what to patch and how.
        private static void Patch(MethodBase target, MethodInfo method, string kind)
        {
            PatchProcessor proc = _harmony.CreateProcessor(target);
            if (kind == "redirect")
                proc.AddTranspiler(new HarmonyMethod(typeof(PrismGate).GetMethod(nameof(RedirectMouse), BindingFlags.NonPublic | BindingFlags.Static)));
            else if (kind == "prefix") proc.AddPrefix(new HarmonyMethod(method));
            else if (kind == "finalizer") proc.AddFinalizer(new HarmonyMethod(method));
            else proc.AddPostfix(new HarmonyMethod(method));
            proc.Patch();
        }

        // The game's mouse-button reads are engine calls Harmony cannot patch here, so the gate redirects
        // their callers: each call becomes InputGate's gated equivalent.
        private static IEnumerable<CodeInstruction> RedirectMouse(IEnumerable<CodeInstruction> code)
        {
            foreach (CodeInstruction ins in code)
            {
                if ((ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt) && ins.operand is MethodBase called)
                {
                    MethodInfo to = InputGate.RedirectFor(called);
                    if (to != null) { ins.opcode = OpCodes.Call; ins.operand = to; }
                }
                yield return ins;
            }
        }
    }
}
