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
            Bind<float> overlayScale, Bind<Color> accent, Bind<bool> animations, Bind<float> duration, float maxDuration,
            Bind<int> language = null)
        {
            Suite.AlignHeader(C.PageHeader(parent, "Appearance", null).Root);
            var size = C.Card(parent, language != null ? "Language and scale" : "Scale");
            if (language != null)
                C.Dropdown(size, "Language", language, o => o.Items = new[] { "Auto (follow game)", "English", "한국어" });
            var scale = C.ScaleSlider(size, "Overlay scale", overlayScale);
            menuScale(size);
            var style = C.Card(parent, "Style");
            C.Colour(style, "Accent color", accent);
            var animation = C.LeadingToggleGroup(style, "Panel animations", animations);
            C.Slider(animation, "Animation duration", duration,
                o => { o.Min = 0f; o.Max = maxDuration; o.Format = "0.00 s"; o.Step = 0.01f; });
            return scale;
        }

        /* The menu's own size on the overlay row's control, so the two rows match (percent, Reset). The slider only
           picks a size: resizing the window under a drag would move the slider away from the pointer. "Apply" stands
           beside it while the pick differs from the size in use, as on the shell's ScaleRow (a bare multiplier, no Reset). */
        internal static Control<float> MenuScale(VisualElement card, string label, Bind<float> scale, float min, float max, Action applied)
        {
            float? picked = null;
            var c = C.ScaleSlider(card, label, Facet.Bind.To(() => picked ?? scale.Get(),
                v => picked = Mathf.Abs(v - scale.Get()) < 0.001f ? (float?)null : v), min, max);
            var apply = Facet.Ui.Btn(c.Root, "Apply", () =>
            {
                if (picked == null) return;
                float v = picked.Value;
                picked = null;
                scale.Set(v);
                applied();
            });
            apply.name = "scale-apply";
            apply.style.marginRight = 0f;
            apply.style.flexShrink = 0f;
            // Before the slider, which is held to the row's end: the button comes and goes without moving it.
            var control = c.Root.Q("control");
            if (control != null && control.parent == c.Root) c.Root.Insert(c.Root.IndexOf(control), apply);
            Action show = () => apply.style.display = picked != null ? DisplayStyle.Flex : DisplayStyle.None;
            show();
            apply.schedule.Execute(show).Every(50);   // also after an undo, which raises no change
            return c;
        }
    }
}
