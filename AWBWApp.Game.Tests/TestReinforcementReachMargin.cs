using AWBWApp.Game.Game.Logic;
using NUnit.Framework;

namespace AWBWApp.Game.Tests
{
    /// <summary>
    /// Covers where the line between contested and settled ground falls.
    /// </summary>
    /// <remarks>
    /// Worth its own fixture because the answer is decided by a single comparison, and the case that
    /// goes wrong is not an odd one: it is two players exactly half a turn apart, which is as close to
    /// the definition of a frontline as the measurement gets.
    /// </remarks>
    [TestFixture]
    public class TestReinforcementReachMargin
    {
        /// <summary>
        /// The arrival score the generator computes, in the same single precision it uses.
        /// </summary>
        private static float arrival(int turns, int spent, int range) => turns - 1 + (float)spent / range;

        [Test]
        public void TestADeadHeatIsNeutral()
        {
            Assert.That(ReinforcementReachGenerator.IsNeutralMargin(0), Is.True);
        }

        [Test]
        public void TestTheThresholdItselfIsNeutral()
        {
            Assert.That(ReinforcementReachGenerator.IsNeutralMargin(ReinforcementReachGenerator.NEUTRAL_MARGIN), Is.True,
                "the margin is documented as neutral at or below the threshold, so the threshold is neutral");
        }

        /// <summary>
        /// The case that found this: a tank reaching a tile with one movement point of its second turn
        /// spent, against another arriving with four spent. Half a turn apart exactly.
        /// </summary>
        /// <remarks>
        /// Subtracting the two single precision arrivals gives 0.500000119, not 0.5, so comparing it
        /// against the threshold outright calls the most contested ground on the map settled. The real
        /// margin is a difference of sixths and cannot land between 0.5 and that.
        /// </remarks>
        [Test]
        public void TestHalfATurnApartIsNeutralDespiteRounding()
        {
            var sooner = arrival(2, 1, 6);
            var later = arrival(2, 4, 6);
            var margin = later - sooner;

            Assert.That(margin, Is.GreaterThan(ReinforcementReachGenerator.NEUTRAL_MARGIN),
                "if this stops being true the rounding has changed, not the rule");

            Assert.That(ReinforcementReachGenerator.IsNeutralMargin(margin), Is.True,
                $"a margin of exactly half a turn came out as {margin:0.0000000} and was read as settled ground");
        }

        /// <summary>
        /// The tolerance has to be far too small to swallow a real gap.
        /// </summary>
        /// <remarks>
        /// A margin is a difference of two arrivals, so it moves in steps of a whole move's fraction —
        /// a sixth of a turn for a tank, a ninth for the fastest thing on the board. The next margin
        /// above the threshold is therefore the better part of a tenth of a turn clear of it.
        /// </remarks>
        [TestCase(6)]
        [TestCase(9)]
        public void TestTheNextMarginUpIsNotNeutral(int range)
        {
            var margin = ReinforcementReachGenerator.NEUTRAL_MARGIN + 1f / range;

            Assert.That(ReinforcementReachGenerator.IsNeutralMargin(margin), Is.False,
                $"a margin of {margin:0.0000} is a clear half turn and more, and should read as settled");
        }

        [Test]
        public void TestAWideMarginIsNotNeutral()
        {
            Assert.That(ReinforcementReachGenerator.IsNeutralMargin(2), Is.False);
            Assert.That(ReinforcementReachGenerator.IsNeutralMargin(float.PositiveInfinity), Is.False,
                "a tile nobody else can reach at all is the opposite of contested");
        }
    }
}
