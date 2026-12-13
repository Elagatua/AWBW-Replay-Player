using System;
using osuTK;
using osuTK.Graphics;

namespace AWBWApp.Game.Helpers
{
    /// <summary>
    /// Conversions to and from Oklab, a colour space whose distances match what the eye reports.
    /// </summary>
    /// <remarks>
    /// sRGB is not perceptually even: two colours the same numeric distance apart can look nothing
    /// alike, and "brighter" in RGB often only means "more green". Anything that needs to reason
    /// about how strong a colour looks, rather than what its bytes are, has to leave sRGB first.
    /// <para>
    /// The useful form here is the polar one — lightness, chroma and hue. Hue is what a colour
    /// <em>is</em>, chroma is how much of it there is, and lightness is how bright. Holding hue
    /// while moving the other two is how a palette is evened out without any colour changing
    /// identity.
    /// </para>
    /// <para>
    /// The matrices are Björn Ottosson's, from the original description of the space.
    /// </para>
    /// </remarks>
    public static class OklabHelper
    {
        /// <summary>
        /// Converts an sRGB colour to Oklab, as (lightness, a, b). Alpha is not involved.
        /// </summary>
        public static Vector3 ToOklab(this Color4 colour)
        {
            var r = toLinear(colour.R);
            var g = toLinear(colour.G);
            var b = toLinear(colour.B);

            var l = MathF.Cbrt(0.4122214708f * r + 0.5363325363f * g + 0.0514459929f * b);
            var m = MathF.Cbrt(0.2119034982f * r + 0.6806995451f * g + 0.1073969566f * b);
            var s = MathF.Cbrt(0.0883024619f * r + 0.2817188376f * g + 0.6299787005f * b);

            return new Vector3(
                0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s,
                1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s,
                0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s);
        }

        /// <summary>
        /// Converts Oklab back to sRGB. The result is <em>not</em> clamped, because whether it fell
        /// outside the range is the question <see cref="MaxChroma"/> is asking.
        /// </summary>
        public static Vector3 FromOklab(Vector3 lab)
        {
            var l = cube(lab.X + 0.3963377774f * lab.Y + 0.2158037573f * lab.Z);
            var m = cube(lab.X - 0.1055613458f * lab.Y - 0.0638541728f * lab.Z);
            var s = cube(lab.X - 0.0894841775f * lab.Y - 1.2914855480f * lab.Z);

            return new Vector3(
                toGamma(+4.0767416621f * l - 3.3077115913f * m + 0.2309699292f * s),
                toGamma(-1.2684380046f * l + 2.6097574011f * m - 0.3413193965f * s),
                toGamma(-0.0041960863f * l - 0.7034186147f * m + 1.7076147010f * s));
        }

        /// <summary>
        /// Builds an sRGB colour from lightness, chroma and hue, clamped into range.
        /// </summary>
        /// <param name="lightness">0 is black, 1 is white.</param>
        /// <param name="chroma">How far from grey. 0 is a neutral; the usable ceiling depends on the hue.</param>
        /// <param name="hue">In radians.</param>
        /// <param name="alpha">Carried through untouched.</param>
        public static Color4 FromPolar(float lightness, float chroma, float hue, float alpha = 1)
        {
            var rgb = FromOklab(new Vector3(lightness, chroma * MathF.Cos(hue), chroma * MathF.Sin(hue)));

            return new Color4(
                Math.Clamp(rgb.X, 0, 1),
                Math.Clamp(rgb.Y, 0, 1),
                Math.Clamp(rgb.Z, 0, 1),
                alpha);
        }

        /// <summary>
        /// The largest chroma this hue can actually reach at this lightness without leaving sRGB.
        /// </summary>
        /// <remarks>
        /// The answer differs enormously by hue — a screen can show a far more colourful red than it
        /// can a cyan — which is the whole reason a palette taken at face value is uneven. There is
        /// no closed form for the boundary, so this bisects it. Monotone in chroma at a fixed hue and
        /// lightness, so bisection is exact to the precision asked for.
        /// </remarks>
        public static float MaxChroma(float lightness, float hue)
        {
            var cosine = MathF.Cos(hue);
            var sine = MathF.Sin(hue);

            var low = 0f;
            var high = max_searchable_chroma;

            for (int i = 0; i < chroma_search_steps; i++)
            {
                var middle = (low + high) * 0.5f;

                if (inGamut(FromOklab(new Vector3(lightness, middle * cosine, middle * sine))))
                    low = middle;
                else
                    high = middle;
            }

            return low;
        }

        /// <summary>
        /// The lightness at which this hue is at its most colourful in sRGB — its cusp.
        /// </summary>
        /// <remarks>
        /// Every hue has one, and they are nowhere near each other: yellow peaks up around 0.93
        /// where it is almost white, blue down at 0.46 where it is nearly navy. That is not a defect
        /// of the colour space, it is what a screen can do — which is why a palette drawn at one
        /// lightness is dim at some hues and not others, and why "as colourful as this hue gets"
        /// is a more useful target than any single number.
        /// </remarks>
        public static float CuspLightness(float hue)
        {
            var best = 0.5f;
            var bestChroma = -1f;

            //Coarse pass over the whole range.
            for (var lightness = 0.2f; lightness <= 0.97f; lightness += 0.01f)
            {
                var chroma = MaxChroma(lightness, hue);

                if (chroma <= bestChroma)
                    continue;

                bestChroma = chroma;
                best = lightness;
            }

            //Then a fine one either side of it. The boundary is smooth and single peaked in
            //lightness at a fixed hue, so there is no second maximum to be missed by narrowing.
            var from = best - 0.01f;
            var to = best + 0.01f;

            for (var lightness = from; lightness <= to; lightness += 0.001f)
            {
                var chroma = MaxChroma(lightness, hue);

                if (chroma <= bestChroma)
                    continue;

                bestChroma = chroma;
                best = lightness;
            }

            return best;
        }

        /// <summary>
        /// Far beyond anything sRGB holds at any hue, so the search always starts astride the answer.
        /// </summary>
        private const float max_searchable_chroma = 0.45f;

        /// <summary>
        /// Halving 24 times resolves the boundary to well under one 8-bit step.
        /// </summary>
        private const int chroma_search_steps = 24;

        /// <summary>
        /// A hair of slack, so a colour already sitting exactly on the boundary is not rejected by
        /// its own rounding error.
        /// </summary>
        private const float gamut_epsilon = 0.0005f;

        private static bool inGamut(Vector3 rgb) =>
            rgb.X >= -gamut_epsilon && rgb.X <= 1 + gamut_epsilon &&
            rgb.Y >= -gamut_epsilon && rgb.Y <= 1 + gamut_epsilon &&
            rgb.Z >= -gamut_epsilon && rgb.Z <= 1 + gamut_epsilon;

        private static float toLinear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

        private static float toGamma(float c) => c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(MathF.Max(c, 0), 1 / 2.4f) - 0.055f;

        private static float cube(float c) => c * c * c;
    }
}
