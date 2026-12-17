using System.Collections.Generic;
using AWBWApp.Game.UI.Replay;
using NUnit.Framework;

namespace AWBWApp.Game.Tests.StorageTests
{
    [TestFixture]
    public class TestIncomeLead
    {
        private const long first = 1;
        private const long second = 2;

        /// <summary>
        /// Builds alternating turns, first player then second, with the given incomes per day.
        /// </summary>
        private static List<TurnEconomy> turns(params (int First, int Second)[] days)
        {
            var list = new List<TurnEconomy>();

            for (int i = 0; i < days.Length; i++)
            {
                list.Add(new TurnEconomy { PlayerID = first, Day = i + 1, StartingIncome = days[i].First });
                list.Add(new TurnEconomy { PlayerID = second, Day = i + 1, StartingIncome = days[i].Second });
            }

            return list;
        }

        private static readonly (int, int) opening_day = (3000, 3000);

        [Test]
        public void TestLeadIsMeasuredAgainstTheOpponentsMidpoint()
        {
            var economies = turns(opening_day, opening_day, opening_day, (10000, 10000), (12000, 10000), (14000, 10000));
            var last = economies.Count - 1;

            //First player, day 5: 31000 against the midpoint of 19000 and 29000.
            Assert.That(EconomyStatsPopup.CalculateIncomeLead(economies, 8, last, first, second), Is.EqualTo(31000 - 24000));

            //Second player, day 5: 29000 against the midpoint of 31000 and 45000.
            Assert.That(EconomyStatsPopup.CalculateIncomeLead(economies, 9, last, second, first), Is.EqualTo(29000 - 38000));
        }

        [Test]
        public void TestLeadIsOmittedForTheFirstThreeDays()
        {
            var economies = turns((3000, 4000), (3000, 5000), (3000, 6000), (8000, 6000), (8000, 6000));
            var last = economies.Count - 1;

            for (int i = 0; i < 6; i++)
                Assert.That(EconomyStatsPopup.CalculateIncomeLead(economies, i, last, economies[i].PlayerID, economies[i].PlayerID == first ? second : first), Is.Null, $"Turn {i}");

            Assert.That(EconomyStatsPopup.CalculateIncomeLead(economies, 6, last, first, second), Is.Not.Null);
            Assert.That(EconomyStatsPopup.CalculateIncomeLead(economies, 7, last, second, first), Is.Not.Null);
        }

        [Test]
        public void TestLeadIsOmittedUntilTheOpponentsNextTurnIsReached()
        {
            var economies = turns(opening_day, opening_day, opening_day, (10000, 10000), (12000, 11000));

            //Showing turn 8: the second player's day 5 is in the replay but has not been reached.
            Assert.That(EconomyStatsPopup.CalculateIncomeLead(economies, 8, 8, first, second), Is.Null);

            //The last turn of the game has no next opponent turn at all.
            Assert.That(EconomyStatsPopup.CalculateIncomeLead(economies, 9, 9, second, first), Is.Null);
        }
    }
}
