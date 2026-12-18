using System;
using UnityEngine;
using UnityEngine.UIElements;
using Facet;
using PrismLib.UI.Toolkit;
using C = Facet.Controls;

namespace Sapphire.UI.Menu
{
    // Kept free of game types so the same page runs in PrismPreview.
    internal static class Appearance
    {
        internal static Control<float> Build(VisualElement parent, Action<VisualElement> menuScale,
            Bind<float> overlayScale, Bind<Color> accent, Bind<bool> animations, Bind<float> duration, float maxDuration)
        {
            Suite.AlignHeader(C.PageHeader(parent, "Appearance", null).Root);
            var size = C.Card(parent, "Scale");
            var scale = C.ScaleSlider(size, "Overlay scale", overlayScale);
            menuScale(size);
            var style = C.Card(parent, "Style");
            C.Colour(style, "Accent colour", accent);
            var animation = C.LeadingToggleGroup(style, "Panel animations", animations);
            C.Slider(animation, "Animation duration (s)", duration,
                o => { o.Min = 0f; o.Max = maxDuration; o.Format = "0.00"; o.Step = 0.01f; });
            return scale;
        }
    }
}
