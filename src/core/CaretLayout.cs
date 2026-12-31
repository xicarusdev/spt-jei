using System;

namespace XicarusJei;

// Coordinates in the same top-left canvas space as the search viewport.
// Use actual glyph metrics, including kerning, a horizontal scroll offset and the current caret index.
internal static class CaretLayout
{
    internal static (float x, float y, float width, float height) Fit(
        float advance,
        float baseline,
        float ascent,
        float descent,
        float width,
        float height,
        float size,
        float scale)
    {
        if (!float.IsFinite(width) || !float.IsFinite(height) || width <= 0 || height <= 0)
            return default;
        scale = float.IsFinite(scale) ? Math.Clamp(scale, .25f, 8f) : 1f;
        size = float.IsFinite(size) && size > 0 ? size : 16f;
        var w = Math.Min(width, Math.Max(1, MathF.Round(1.35f * scale)) / scale);
        float h = Math.Min(height, MathF.Round(1.07f * size * scale) / scale);
        var cx = float.IsFinite(advance) ? advance : 0;
        var center = float.IsFinite(ascent) && float.IsFinite(descent) && descent > ascent && descent - ascent >= size * .60f
            ? (ascent + descent) * .5f
            : baseline - size * .32f;
        if (!float.IsFinite(center) || MathF.Abs(center - height * .5f) > height * .22f)
            center = height * .5f;
        float Pixel(float a) => MathF.Round(a * scale) / scale;
        return (Math.Clamp(Pixel(cx + 1 / scale), 0, width - w), Math.Clamp(Pixel(center - h * .5f), 0, height - h), w, h);
    }

    internal static bool Lit(double elapsed, bool focused, bool selection)
        => focused && !selection && (elapsed <= 0 || elapsed % 1.06 < .56);
}
