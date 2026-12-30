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

        /// <summary>
        /// A tile as the generator would leave it, given what each of two players spends getting there.
        /// </summary>
        private static ReinforcementReachTile tile(int ownerTurn, int ownerSpent, int runnerUpTurn, int runnerUpSpent, int range = 6)
        {
            var owner = arrival(ownerTurn, ownerSpent, range);
            var runnerUp = arrival(runnerUpTurn, runnerUpSpent, range);

            return new ReinforcementReachTile
            {
                OwnerID = 1,
                Arrival = owner,
                ArrivalTurn = ownerTurn,
                Margin = runnerUp - owner,
                RunnerUpTurn = runnerUpTurn
            };
        }

        /// <summary>
        /// The case a user reported on Operation Mincemeat, which is what this rule exists for.
        /// </summary>
        /// <remarks>
        /// Blue Moon arrived on turn 3 having spent 2 of 6, Orange Star on turn 3 having spent all 6.
        /// The margin is 0.67, comfortably past the threshold, so by the fractional rule alone the tile
        /// reads as settled Blue Moon — while Orange Star can put a tank on it that same turn.
        /// </remarks>
        [Test]
        public void TestTheSameTurnIsContestedHoweverWideTheMargin()
        {
            var mincemeat = tile(3, 2, 3, 6);

            Assert.That(mincemeat.Margin, Is.GreaterThan(ReinforcementReachGenerator.NEUTRAL_MARGIN),
                "the margin has to be past the threshold or this test is not testing anything");

            Assert.That(ReinforcementReachGenerator.IsContested(mincemeat), Is.True,
                $"both players stand on this tile on turn 3, but a margin of {mincemeat.Margin:0.000} called it settled");
        }

        /// <summary>
        /// The widest the same turn can be: one player arrives on its first movement point, the other
        /// on its last.
        /// </summary>
        [Test]
        public void TestTheWidestSameTurnGapIsStillContested()
        {
            var widest = tile(3, 1, 3, 6);

            Assert.That(widest.Margin, Is.EqualTo(5f / 6f).Within(1e-5f));
            Assert.That(ReinforcementReachGenerator.IsContested(widest), Is.True);
        }

        /// <summary>
        /// Arriving a whole turn later is the thing the overlay is for, and must still read as settled.
        /// </summary>
        [TestCase(2, 6, 3, 6, TestName = "TestADifferentTurnIsSettled(a turn and no more)")]
        [TestCase(1, 1, 4, 3, TestName = "TestADifferentTurnIsSettled(three turns clear)")]
        public void TestADifferentTurnIsSettled(int ownerTurn, int ownerSpent, int runnerUpTurn, int runnerUpSpent)
        {
            Assert.That(ReinforcementReachGenerator.IsContested(tile(ownerTurn, ownerSpent, runnerUpTurn, runnerUpSpent)), Is.False);
        }

        /// <summary>
        /// Different turns, but a hair apart, which is what the fractional rule is still there for.
        /// </summary>
        /// <remarks>
        /// A turn is a coarse unit and two players can land either side of a boundary while being as
        /// close as the measurement allows: the owner spending its whole turn to arrive at 2.0, the
        /// runner up arriving on the next turn's first point at 2.1667. A sixth of a turn apart and
        /// plainly a frontline, which the same-turn rule alone would miss.
        /// </remarks>
        [Test]
        public void TestEitherSideOfATurnBoundaryIsStillContested()
        {
            var straddling = tile(2, 6, 3, 1);

            Assert.That(straddling.ArrivalTurn, Is.Not.EqualTo(straddling.RunnerUpTurn));
            Assert.That(straddling.Margin, Is.EqualTo(1f / 6f).Within(1e-5f));
            Assert.That(ReinforcementReachGenerator.IsContested(straddling), Is.True);
        }

        /// <summary>
        /// A tile only one player can reach is the opposite of contested, and must not be caught by
        /// two absent turn numbers comparing equal.
        /// </summary>
        [Test]
        public void TestATileNobodyElseReachesIsNotContested()
        {
            var uncontested = new ReinforcementReachTile
            {
                OwnerID = 1,
                Arrival = arrival(2, 3, 6),
                ArrivalTurn = 2,
                Margin = float.PositiveInfinity,
                RunnerUpTurn = int.MaxValue
            };

            Assert.That(ReinforcementReachGenerator.IsContested(uncontested), Is.False);
        }

        /// <summary>
        /// And the degenerate version of the same: a field nobody reaches at all, where both turns are
        /// absent and so equal.
        /// </summary>
        [Test]
        public void TestATileNobodyReachesIsNotContested()
        {
            var empty = new ReinforcementReachTile
            {
                Arrival = float.PositiveInfinity,
                Margin = float.PositiveInfinity,
                ArrivalTurn = int.MaxValue,
                RunnerUpTurn = int.MaxValue
            };

            Assert.That(ReinforcementReachGenerator.IsContested(empty), Is.False,
                "two missing turn numbers are equal to each other, which must not be read as a dead heat");
        }
    }
}
