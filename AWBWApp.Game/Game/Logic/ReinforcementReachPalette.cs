using System;
using System.Collections.Generic;
using AWBWApp.Game.Game.Country;
using AWBWApp.Game.Helpers;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osuTK.Graphics;

namespace AWBWApp.Game.Game.Logic
{
    /// <summary>
    /// The colours the reinforcement reach overlay draws territory in — one per country, derived from
    /// that country's own colour but evened out so that no player's territory shouts while another's
    /// whispers.
    /// </summary>
    /// <remarks>
    /// The faction colours are not usable as they stand. Measured as the overlay actually draws them —
    /// blended over the game's own terrain and compared in Oklab — Orange Star moves a tile two and a
    /// half times as far as Azure Asteroid does. Two separate things cause that.
    /// <para>
    /// The first is the palette's own spread. Chroma runs from 0.307 at Purple Lightning down to
    /// exactly 0.000 at Grey Sky, and Orange Star's <c>#f00009</c> sits precisely on the edge of what
    /// sRGB can show at its hue. There is no headroom above it, so evening the overlay out can only
    /// mean raising the other nineteen.
    /// </para>
    /// <para>
    /// The second is that the map is green, blue and brown. Green Earth, Blue Moon and Teal Galaxy are
    /// camouflaged against the ground they are drawn on, while red and magenta have no competitor
    /// anywhere in the terrain and leap off it. That part cannot be fixed by a palette at all, and is
    /// why the spread narrows rather than closes.
    /// </para>
    /// <para>
    /// The third thing, which is not the palette's fault at all, is fog. A fogged tile is multiplied
    /// by <c>DrawableTile.FOG_COLOUR</c>, and osu!framework multiplies colours in <em>linear</em>
    /// space — so <c>rgb(150,150,150)</c> is a factor of 0.305, not 0.588. Mean terrain lightness
    /// falls from 0.73 to 0.49 under it. Any colour chosen to stand out against clear ground by being
    /// darker than it lands on top of fogged ground instead, which is why the two conditions have to
    /// be weighed together and why a country is judged on whichever of them it does worse in.
    /// </para>
    /// <para>
    /// What is done about it: keep every country's hue, which is what carries its identity, and draw
    /// it at the lightness where that hue is most colourful — but never darker than the country
    /// already is. This is used by the overlay alone; unit sprites and the player list still show the
    /// real faction colour, so a country is still recognisably itself without the territory wash
    /// being a lottery.
    /// </para>
    /// <para>
    /// Measured worst-case across fog and clear, that takes the spread from 3.82 times down to about
    /// two, and doubles the floor. Nineteen of the twenty countries gain; Blue Moon and Purple
    /// Lightning move by less than a thousandth, because they were already sitting at their own cusp
    /// and there was never anything to take from them.
    /// </para>
    /// </remarks>
    public static class ReinforcementReachPalette
    {

        /// <summary>
        /// Below this, a colour has no hue worth keeping and one has to be chosen for it.
        /// </summary>
        /// <remarks>
        /// Grey Sky is chroma 0.000, Noir Eclipse 0.018 and Jade Sun 0.037. At that distance from
        /// grey the hue angle is rounding noise, so amplifying it would pick a colour at random.
        /// Everything else in the palette is 0.07 or above, so nothing sits near this line.
        /// </remarks>
        private const float neutral_chroma = 0.04f;

        private static float degrees(float d) => d * MathF.PI / 180f;

        /// <summary>
        /// Hues for the three countries that are too close to grey to have one, keyed by country code.
        /// </summary>
        /// <remarks>
        /// A near-neutral tint can only darken a tile, never colour it, and the eye reads that as
        /// shading rather than as territory — which is why Grey Sky looks invisible on the map even
        /// though it is mid-table on the measurements. Each is placed to suit the country's name and
        /// to fall in a gap the rest of the palette leaves open: Grey Sky a steel blue, Jade Sun the
        /// blue-green jade actually is, Noir Eclipse a deep crimson.
        /// </remarks>
        private static readonly Dictionary<string, float> neutral_hues = new Dictionary<string, float>
        {
            { "gs", degrees(230) }, //Grey Sky
            { "js", degrees(163) }, //Jade Sun
            { "ne", degrees(355) }, //Noir Eclipse
        };

        /// <summary>
        /// Derived colours are cached by country code, since the answer never changes and the search
        /// in <see cref="OklabHelper.MaxChroma"/> is not free. The overlay asks for these on every
        /// rebuild, which is most actions.
        /// </summary>
        private static readonly Dictionary<string, Color4> cache = new Dictionary<string, Color4>();

        /// <summary>
        /// The colour the overlay should draw this country's territory in.
        /// </summary>
        public static Color4 GetColour(CountryData country)
        {
            if (country == null)
                return Color4.White;

            lock (cache)
            {
                if (cache.TryGetValue(country.Code, out var cached))
                    return cached;

                var colour = normalise(country);
                cache[country.Code] = colour;
                return colour;
            }
        }

        private static Color4 normalise(CountryData country)
        {
            var source = Color4Extensions.FromHex(country.Colours["playerList"]);

            var lab = source.ToOklab();
            var chroma = MathF.Sqrt(lab.Y * lab.Y + lab.Z * lab.Z);

            float hue;
            var neutral = chroma < neutral_chroma;

            if (!neutral)
                hue = MathF.Atan2(lab.Z, lab.Y);
            else if (neutral_hues.TryGetValue(country.Code, out var assigned))
                hue = assigned;
            else
                return source; //A near-neutral nobody has named a hue for. Leave it be rather than invent one.

            var cusp = OklabHelper.CuspLightness(hue);

            //Never darker than the country already is. A tint that is darker than the ground it
            //covers disappears the moment that ground is fogged, and the countries this is meant to
            //rescue are exactly the dark ones — so taking anybody downwards would be self defeating.
            //A near-neutral has no lightness worth keeping either, so it simply takes the cusp.
            var lightness = neutral ? cusp : MathF.Max(lab.X, cusp);

            return OklabHelper.FromPolar(lightness, OklabHelper.MaxChroma(lightness, hue), hue);
        }
    }
}
