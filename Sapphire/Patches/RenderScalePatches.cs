using HarmonyLib;
using UnityEngine;

namespace Sapphire
{
    /* Play mode draws the world (both background cameras and the main one) into scrCamera.camRT,
       a render texture the game sizes to the screen, which the overlay camera's quad stretches
       over the screen; text and menus draw after it at the screen's own resolution. Sizing camRT
       by Settings.PlayRenderHeight instead makes the world cheaper to draw while text stays sharp.
       The editor turns camRT off and draws straight to the screen; below the screen's size Tick
       turns it on there too.
       Filters that size themselves by Screen.width (blur, pixelate, glow) look a little
       different below the screen's own size. */
    internal static class RenderScalePatches
    {
        // The common heights offered, tallest first; 0 (Auto) is the screen's own size.
        internal static readonly int[] Heights = { 2160, 1440, 1080, 900, 720, 540 };

        internal static int Setting
        {
            get { var s = MainClass.Settings; return s != null ? s.PlayRenderHeight : 0; }
            set { var s = MainClass.Settings; if (s == null || s.PlayRenderHeight == value) return; s.PlayRenderHeight = value; MainClass.SaveSettings(); }
        }

        // Auto, or a height at least the screen's, draws at the screen's size: never above it.
        internal static int HeightFor(int setting) => setting <= 0 || setting >= Screen.height ? Screen.height : setting;
        internal static int WidthFor(int height) => Mathf.Max(1, Mathf.RoundToInt(Screen.width * (float)height / Mathf.Max(1, Screen.height)));
        internal static string Label(int setting)
        {
            int h = HeightFor(setting);
            return WidthFor(h) + "×" + h;
        }

        private static int H => Mathf.Max(1, HeightFor(Setting));
        private static int W => WidthFor(H);

        // The camRT this made below the screen's size; the cameras drawing into it get their screen mapping rescaled.
        private static RenderTexture _current;
        private static readonly System.Reflection.FieldInfo UseRT = AccessTools.Field(typeof(scrCamera), "useRTCam");

        /* The editor draws straight to the screen (scnEditor turns camRT off at Start and on every
           return to edit mode). Below the screen's size, this turns it back on, so the editor is drawn
           like play mode: into camRT at the chosen size, stretched over the screen, text and menus
           at full size. At the screen's own size it is left (or put back) off. */
        internal static void Tick()
        {
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (ed == null || ed.playMode || UseRT == null) return;
            var cam = GameCompat.Camera;
            if (cam != null) Switch(cam);
        }

        // Apart: before 2.8 the camera has no render texture to switch (UseRT is null there).
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void Switch(scrCamera cam)
        {
            bool want = H < Screen.height, on = (bool)UseRT.GetValue(cam);
            if (on != want) cam.SetupRTCam(want);
        }

        /* A camera drawing into our smaller camRT maps screen points by its own pixel size, so a
           mouse at screen (x, y) landed at (x, y) of the smaller image: clicks hit the wrong tiles.
           These convert between the screen and that image for the cameras drawing into it, so every
           caller (the editor's mouse, Sapphire's overlays, UI raycasts) keeps using screen points. */
        private static bool Map(Camera c, out float kx, out float ky)
        {
            kx = ky = 1f;
            var rt = _current;
            if (rt == null || c.targetTexture != rt) return false;
            kx = rt.width / (float)Screen.width;
            ky = rt.height / (float)Screen.height;
            return true;
        }

        [HarmonyPatch(typeof(Camera), nameof(Camera.ScreenToWorldPoint), new[] { typeof(Vector3), typeof(Camera.MonoOrStereoscopicEye) })]
        private static class ScreenToWorld
        {
            private static void Prefix(Camera __instance, ref Vector3 position)
            { if (Map(__instance, out float kx, out float ky)) { position.x *= kx; position.y *= ky; } }
        }

        [HarmonyPatch(typeof(Camera), nameof(Camera.WorldToScreenPoint), new[] { typeof(Vector3), typeof(Camera.MonoOrStereoscopicEye) })]
        private static class WorldToScreen
        {
            private static void Postfix(Camera __instance, ref Vector3 __result)
            { if (Map(__instance, out float kx, out float ky)) { __result.x /= kx; __result.y /= ky; } }
        }

        [HarmonyPatch(typeof(Camera), "ScreenPointToRay", new[] { typeof(Vector2), typeof(Camera.MonoOrStereoscopicEye) })]
        private static class ScreenToRay
        {
            private static void Prefix(Camera __instance, ref Vector2 pos)
            { if (Map(__instance, out float kx, out float ky)) { pos.x *= kx; pos.y *= ky; } }
        }

        [HarmonyPatch(typeof(Camera), nameof(Camera.ScreenToViewportPoint))]
        private static class ScreenToViewport
        {
            private static void Prefix(Camera __instance, ref Vector3 position)
            { if (Map(__instance, out float kx, out float ky)) { position.x *= kx; position.y *= ky; } }
        }

        [HarmonyPatch(typeof(Camera), nameof(Camera.ViewportToScreenPoint))]
        private static class ViewportToScreen
        {
            private static void Postfix(Camera __instance, ref Vector3 __result)
            { if (Map(__instance, out float kx, out float ky)) { __result.x /= kx; __result.y /= ky; } }
        }

        // UI raycasters skip a pointer outside the camera's pixel rect: give them the screen's.
        [HarmonyPatch(typeof(Camera), nameof(Camera.pixelRect), MethodType.Getter)]
        private static class PixelRect
        {
            private static void Postfix(Camera __instance, ref Rect __result)
            {
                if (Map(__instance, out float kx, out float ky))
                    __result = new Rect(__result.x / kx, __result.y / ky, __result.width / kx, __result.height / ky);
            }
        }

        // The game remakes camRT when it isn't the screen's size; ours is the size it should be.
        [HarmonyPatch(typeof(scrCamera), "camRTNeedsRecreation", MethodType.Getter)]
        private static class NeedsRecreationPatch
        {
            private static bool Prepare() => UseRT != null;
            private static void Postfix(RenderTexture ___camRT, ref bool __result)
            {
                __result = ___camRT == null || ___camRT.width != W || ___camRT.height != H;
            }
        }

        /* The game's remake (in Update) creates camRT at the screen's size, refits the quad and
           points the cameras and quad at it; this then swaps in one at our size, once per change
           of screen size or setting. */
        [HarmonyPatch(typeof(scrCamera), "Update")]
        private static class UpdatePatch
        {
            private static bool Prepare() => UseRT != null;
            private static void Postfix(scrCamera __instance, ref RenderTexture ___camRT, bool ___useRTCam, MeshRenderer ___camQuadMesh)
            {
                var old = ___camRT;
                if (!___useRTCam || old == null) return;
                int w = W, h = H;
                if (old.width == w && old.height == h)
                {
                    _current = w < Screen.width || h < Screen.height ? old : null;   // also one made before a reload
                    return;
                }
                ___camRT = new RenderTexture(w, h, 24);
                _current = w < Screen.width || h < Screen.height ? ___camRT : null;
                __instance.SetupRTCam(true);
                // with a custom frame rate the quad shows the game's copy, which is blitted from camRT
                if (!__instance.enableCustomFPS && ___camQuadMesh != null) ___camQuadMesh.material.mainTexture = ___camRT;
                old.Release();
                Object.Destroy(old);
                SapphireLog.Debug("RenderScale: world drawn at " + w + "x" + h + " (" + Screen.width + "x" + Screen.height + " screen)");
            }
        }
    }
}
