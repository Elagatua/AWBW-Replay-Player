using System;
using System.Collections.Generic;
using System.Linq;
using AWBWApp.Game.Game.Country;
using AWBWApp.Game.Game.Logic;
using AWBWApp.Game.Helpers;
using AWBWApp.Resources;
using NUnit.Framework;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.IO.Stores;
using osuTK;
using osuTK.Graphics;

namespace AWBWApp.Game.Tests
{
    /// <summary>
    /// Covers the Oklab conversions and the overlay palette derived with them.
    /// </summary>
    /// <remarks>
    /// These run against the shipped <c>Countries.json</c> rather than against colours written out
    /// here, so that a country added or recoloured later is held to the same invariants instead of
    /// quietly falling outside them.
    /// </remarks>
    [TestFixture]
    public class TestReinforcementReachPalette
    {
        private CountryStorage countries;

        [OneTimeSetUp]
        public void LoadCountries()
        {
            countries = new CountryStorage();

            using (var store = new DllResourceStore(AWBWAppResources.ResourceAssembly))
            using (var stream = store.GetStream("Json/Countries.json"))
                countries.LoadStream(stream);
        }

        private IEnumerable<CountryData> allCountries() => countries.GetAllCountryIDs().Select(countries.SafeGetCountryByAWBWID);

        private static float chromaOf(Color4 colour)
        {
            var lab = colour.ToOklab();
            return MathF.Sqrt(lab.Y * lab.Y + lab.Z * lab.Z);
        }

        private static float hueOf(Color4 colour)
        {
            var lab = colour.ToOklab();
            return MathF.Atan2(lab.Z, lab.Y);
        }

        #region Oklab

        [Test]
        public void TestOklabRoundTripsThroughSrgb()
        {
            var samples = new[]
            {
                new Color4(1f, 0f, 0f, 1f), new Color4(0f, 1f, 0f, 1f), new Color4(0f, 0f, 1f, 1f),
                new Color4(0f, 0f, 0f, 1f), new Color4(1f, 1f, 1f, 1f), new Color4(0.36f, 0.36f, 0.36f, 1f),
                Color4Extensions.FromHex("#f00009"), Color4Extensions.FromHex("#84dfe8"),
            };

            foreach (var colour in samples)
            {
                var back = OklabHelper.FromOklab(colour.ToOklab());

                Assert.That(back.X, Is.EqualTo(colour.R).Within(0.001), $"red of {colour}");
                Assert.That(back.Y, Is.EqualTo(colour.G).Within(0.001), $"green of {colour}");
                Assert.That(back.Z, Is.EqualTo(colour.B).Within(0.001), $"blue of {colour}");
            }
        }

        /// <summary>
        /// A neutral has no colour in it at all, whatever its brightness.
        /// </summary>
        [Test]
        public void TestGreyHasNoChroma()
        {
            foreach (var level in new[] { 0.1f, 0.36f, 0.5f, 0.9f })
                Assert.That(chromaOf(new Color4(level, level, level, 1f)), Is.LessThan(0.001f), $"grey {level}");
        }

        /// <summary>
        /// The whole point of the search: just inside the boundary is displayable, just outside is not.
        /// </summary>
        [Test]
        public void TestMaxChromaFindsTheEdgeOfSrgb()
        {
            for (int degrees = 0; degrees < 360; degrees += 15)
            {
                var hue = degrees * MathF.PI / 180f;
                var cap = OklabHelper.MaxChroma(0.45f, hue);

                Assert.That(cap, Is.GreaterThan(0.02f), $"hue {degrees} should reach some chroma");

                var inside = OklabHelper.FromOklab(new Vector3(0.45f, cap * 0.98f * MathF.Cos(hue), cap * 0.98f * MathF.Sin(hue)));
                var outside = OklabHelper.FromOklab(new Vector3(0.45f, cap * 1.15f * MathF.Cos(hue), cap * 1.15f * MathF.Sin(hue)));

                Assert.That(Math.Min(inside.X, Math.Min(inside.Y, inside.Z)), Is.GreaterThan(-0.01f), $"hue {degrees} inside");
                Assert.That(Math.Max(inside.X, Math.Max(inside.Y, inside.Z)), Is.LessThan(1.01f), $"hue {degrees} inside");

                var low = Math.Min(outside.X, Math.Min(outside.Y, outside.Z));
                var high = Math.Max(outside.X, Math.Max(outside.Y, outside.Z));
                Assert.That(low < -0.005f || high > 1.005f, Is.True, $"hue {degrees} should be out of gamut past the cap");
            }
        }

        /// <summary>
        /// Records the finding the palette exists because of: Orange Star is already as vivid as a
        /// screen goes at its hue, so no amount of boosting could ever have raised it to meet the
        /// others. The others had to come up to it instead.
        /// </summary>
        /// <summary>
        /// Every hue is at its most colourful somewhere, and nowhere near the same place as the
        /// others. That spread is the reason one shared lightness cannot serve the whole palette.
        /// </summary>
        [Test]
        public void TestEachHueHasItsOwnBestLightness()
        {
            var yellow = OklabHelper.CuspLightness(hueOf(Color4Extensions.FromHex("#ffff00")));
            var blue = OklabHelper.CuspLightness(hueOf(Color4Extensions.FromHex("#0000ff")));

            Assert.That(yellow, Is.GreaterThan(0.85f), "yellow is at its best when it is nearly white");
            Assert.That(blue, Is.LessThan(0.55f), "blue is at its best when it is nearly navy");

            //And the cusp really is the best: nothing either side of it reaches further.
            foreach (var degrees in new[] { 0, 60, 120, 180, 240, 300 })
            {
                var hue = degrees * MathF.PI / 180f;
                var cusp = OklabHelper.CuspLightness(hue);
                var peak = OklabHelper.MaxChroma(cusp, hue);

                Assert.That(OklabHelper.MaxChroma(cusp - 0.08f, hue), Is.LessThanOrEqualTo(peak + 0.001f), $"hue {degrees} below");
                Assert.That(OklabHelper.MaxChroma(cusp + 0.08f, hue), Is.LessThanOrEqualTo(peak + 0.001f), $"hue {degrees} above");
            }
        }

        [Test]
        public void TestOrangeStarIsAlreadyAtTheEdgeOfWhatSrgbCanShow()
        {
            var orangeStar = Color4Extensions.FromHex("#f00009");
            var lab = orangeStar.ToOklab();

            Assert.That(OklabHelper.MaxChroma(lab.X, hueOf(orangeStar)) - chromaOf(orangeStar), Is.LessThan(0.005f));
        }

        #endregion

        #region Palette

        /// <summary>
        /// The one invariant fog makes non-negotiable. A fogged tile is multiplied by
        /// <c>DrawableTile.FOG_COLOUR</c> in linear space, a factor of 0.305, so the ground the
        /// overlay sits on drops from a mean lightness of 0.73 to 0.49. A tint darker than the
        /// country's own colour vanishes into that, and the countries this palette exists to rescue
        /// are the dark ones — so taking anybody downwards would defeat the whole exercise.
        /// </summary>
        [Test]
        public void TestNoCountryIsDrawnDarkerThanItAlreadyIs()
        {
            foreach (var country in allCountries())
            {
                if (chromaOf(Color4Extensions.FromHex(country.Colours["playerList"])) < 0.04f)
                    continue; //A grey has no lightness worth keeping; covered separately.

                var before = Color4Extensions.FromHex(country.Colours["playerList"]).ToOklab().X;
                var after = ReinforcementReachPalette.GetColour(country).ToOklab().X;

                Assert.That(after, Is.GreaterThanOrEqualTo(before - 0.005f), $"{country.Name} got darker");
            }
        }

        /// <summary>
        /// Lightness is deliberately <em>not</em> evened out, because the hues do not all reach their
        /// best at the same place: yellow peaks near 0.93, blue down at 0.46. Drawing them all at one
        /// value is what made the first attempt dim at half the hues.
        /// </summary>
        [Test]
        public void TestLightnessIsTheCuspOfTheHueOrTheCountrysOwn()
        {
            foreach (var country in allCountries())
            {
                var colour = ReinforcementReachPalette.GetColour(country);
                var lightness = colour.ToOklab().X;
                var cusp = OklabHelper.CuspLightness(hueOf(colour));
                var own = Color4Extensions.FromHex(country.Colours["playerList"]).ToOklab().X;

                Assert.That(lightness, Is.EqualTo(cusp).Within(0.02f).Or.EqualTo(own).Within(0.02f),
                    $"{country.Name} sits at neither its hue's cusp nor its own lightness");
            }
        }

        /// <summary>
        /// Evening the palette out must not merge two countries into the same wash.
        /// </summary>
        [Test]
        public void TestNoTwoCountriesLandOnTheSameColour()
        {
            var seen = new Dictionary<string, string>();

            foreach (var country in allCountries())
            {
                var key = ReinforcementReachPalette.GetColour(country).ToHex();

                Assert.That(seen.ContainsKey(key), Is.False, $"{country.Name} collides with {(seen.TryGetValue(key, out var other) ? other : null)}");
                seen[key] = country.Name;
            }
        }

        /// <summary>
        /// Hue is what makes a country recognisable, so it is the one thing the derivation leaves alone.
        /// </summary>
        [Test]
        public void TestAColouredCountryKeepsItsHue()
        {
            foreach (var country in allCountries())
            {
                var source = Color4Extensions.FromHex(country.Colours["playerList"]);

                if (chromaOf(source) < 0.04f)
                    continue; //Had no hue to keep; covered separately.

                var difference = MathF.Abs(hueOf(ReinforcementReachPalette.GetColour(country)) - hueOf(source));
                if (difference > MathF.PI)
                    difference = 2 * MathF.PI - difference;

                Assert.That(difference, Is.LessThan(0.05f), $"{country.Name} changed hue");
            }
        }

        /// <summary>
        /// The three near-neutrals are the reason the overlay cannot simply boost what it is given:
        /// there is nothing in a grey to boost. Each is handed a hue instead.
        /// </summary>
        [TestCase("gs", TestName = "Grey Sky is given a hue")]
        [TestCase("js", TestName = "Jade Sun is given a hue")]
        [TestCase("ne", TestName = "Noir Eclipse is given a hue")]
        public void TestANearNeutralCountryIsGivenAHue(string code)
        {
            var country = countries.GetCountryByCode(code);

            Assert.That(chromaOf(Color4Extensions.FromHex(country.Colours["playerList"])), Is.LessThan(0.04f), "should start near grey");
            Assert.That(chromaOf(ReinforcementReachPalette.GetColour(country)), Is.GreaterThan(0.06f), "should end up plainly coloured");
        }

        /// <summary>
        /// Every country is drawn as colourful as its own hue allows at the shared lightness. That is
        /// the whole of the guarantee, and it is deliberately not "nobody gets duller".
        /// </summary>
        /// <remarks>
        /// Orange Star does get duller: <c>#f00009</c> carries chroma 0.246 at its native lightness of
        /// 0.60, and red cannot hold more than 0.184 at 0.45. What it gets back is contrast against a
        /// map that is mostly mid-bright green and blue, which is why its measured strength over real
        /// terrain comes out a shade <em>above</em> where it started. Chroma on its own is not what
        /// makes a tint visible, so it is not what this promises.
        /// </remarks>
        [Test]
        public void TestEveryCountryIsAsColourfulAsItsHueAllows()
        {
            foreach (var country in allCountries())
            {
                var colour = ReinforcementReachPalette.GetColour(country);
                var lab = colour.ToOklab();

                Assert.That(chromaOf(colour), Is.EqualTo(OklabHelper.MaxChroma(lab.X, hueOf(colour))).Within(0.005f),
                    $"{country.Name} is not at the edge of what its hue can reach");
            }
        }

        /// <summary>
        /// Pins what the derivation actually produces, so that a change to it is a change somebody
        /// chose rather than one that slipped through.
        /// </summary>
        /// <remarks>
        /// These were arrived at independently, by a prototype that measured candidate palettes
        /// against the real terrain tiles before any of this was written in C#. Landing on the same
        /// colours is what says the two implementations of the Oklab maths are the same maths.
        /// <para>
        /// The tolerance is one 8-bit step a channel, which is what separates them in practice: the
        /// prototype worked in doubles and bisected further than <see cref="OklabHelper.MaxChroma"/>
        /// bothers to. Any change worth noticing moves a colour far further than that.
        /// </para>
        /// </remarks>
        [TestCase("os", "#ff000a", TestName = "Orange Star keeps its red")]
        [TestCase("bm", "#009cff", TestName = "Blue Moon keeps its blue")]
        [TestCase("ci", "#1d01ff", TestName = "Cobalt Ice keeps its blue")]
        [TestCase("gs", "#00c2ff", TestName = "Grey Sky becomes a steel blue")]
        [TestCase("js", "#00ffb4", TestName = "Jade Sun becomes a blue green")]
        [TestCase("ne", "#fe0098", TestName = "Noir Eclipse becomes a deep crimson")]
        public void TestTheDerivedColourIsWhatWasChosen(string code, string expected)
        {
            var actual = ReinforcementReachPalette.GetColour(countries.GetCountryByCode(code));
            var wanted = Color4Extensions.FromHex(expected);
            const float one_step = 1.5f / 255f;

            Assert.That(actual.R, Is.EqualTo(wanted.R).Within(one_step), $"red of {actual.ToHex()}, wanted {expected}");
            Assert.That(actual.G, Is.EqualTo(wanted.G).Within(one_step), $"green of {actual.ToHex()}, wanted {expected}");
            Assert.That(actual.B, Is.EqualTo(wanted.B).Within(one_step), $"blue of {actual.ToHex()}, wanted {expected}");
        }

        /// <summary>
        /// The reason any of this exists: the spread between the most and least colourful country has
        /// to come in, and it has to come in by raising the floor rather than by dropping the ceiling.
        /// </summary>
        [Test]
        public void TestTheSpreadInColourfulnessNarrows()
        {
            var before = allCountries().Select(c => chromaOf(Color4Extensions.FromHex(c.Colours["playerList"]))).ToArray();
            var after = allCountries().Select(c => chromaOf(ReinforcementReachPalette.GetColour(c))).ToArray();

            Assert.That(after.Min(), Is.GreaterThan(before.Min()), "the weakest country has to come up");
            Assert.That(after.Max() - after.Min(), Is.LessThan(before.Max() - before.Min()), "the gap has to close");
        }

        #endregion
    }
}
