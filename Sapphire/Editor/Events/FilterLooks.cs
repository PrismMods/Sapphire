namespace Sapphire
{
    /* The filter picker's chips: what a filter looks like, from its class name. The game sorts its 207
       filters into 34 groups by who wrote them (FX, AAA, EXTRA, …), which says nothing about the look.
       The longest matching start wins. Pure, for tools/filterlooks-check. */
    internal static class FilterLooks
    {
        internal const int Blur = 0, Glitch = 1, Color = 2, Distort = 3, Edges = 4, Light = 5, Weather = 6, Film = 7, Pixel = 8;
        internal static readonly string[] Names =
            { "Blur", "Glitch & TV", "Color", "Distort", "Edges & comics", "Light", "Weather", "Film", "Pixel" };

        private static readonly string[][] Starts =
        {
            new[] { "Blur", "Sharpen" },
            new[] { "TV", "VHS", "Real_VHS", "Noise", "Glitch", "NewGlitch", "Broken", "FX_Glitch", "FX_Scan", "FX_Screens",
                    "FX_DigitalMatrix", "Retro", "AAA_SuperComputer" },
            new[] { "Color", "Gradients", "Oculus", "NightVision", "FX_InverChromiLum", "FX_ZebraColor", "FX_Funk", "FX_Psycho",
                    "TV_Posterize", "Alien", "Lut" },
            new[] { "Distortion", "Vision", "Vision_AuraDistortion", "EyesVision", "Fly", "Flip", "EXTRA", "Special", "FX_Drunk",
                    "FX_EarthQuake", "FX_Mirror", "FX_Hypno", "AAA_SuperHexagon" },
            new[] { "Edge", "Drawing" },
            new[] { "Light", "Glow", "Blur_Bloom", "Vision_Aura", "Vision_Plasma", "Vision_Rainbow", "FX_Plasma", "FX_Spot",
                    "FX_DarkMatter" },
            new[] { "Atmosphere", "Blizzard", "Rain", "AAA_WaterDrop" },
            new[] { "Film", "OldFilm", "TV_Old", "TV_Vintage", "TV_WideScreen", "Color_Noise" },
            new[] { "Pixel", "FX_8bits", "FX_Ascii", "FX_Dot", "FX_superDot", "FX_Grid", "FX_Hexagon" },
        };

        // `name` without "CameraFilterPack_"; -1 for one a later game adds under a new start (shown in All).
        internal static int Of(string name)
        {
            int look = -1, len = 0;
            for (int i = 0; i < Starts.Length; i++)
                foreach (var s in Starts[i])
                    if (s.Length > len && name.StartsWith(s, System.StringComparison.Ordinal)) { look = i; len = s.Length; }
            return look;
        }
    }
}
