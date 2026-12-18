using System.Collections.Generic;
using AWBWApp.Game.Game.Logic;
using NUnit.Framework;

namespace AWBWApp.Game.Tests.StorageTests
{
    [TestFixture]
    public class TestIncomeLead
    {
        private const long first = 1;
        private const long second = 2;

        private static readonly (int, int) opening_day = (3000, 3000);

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

        /// <summary>
        /// The lead on a player's row, with the replay shown up to <paramref name="lastVisibleTurn"/>, as the in-game window works it out.
        /// </summary>
        private static long? leadAt(List<TurnEconomy> economies, int rowTurn, int lastVisibleTurn)
        {
            var player = economies[rowTurn].PlayerID;
            var opponent = player == first ? second : first;

            var own = ReplayEconomy.ForPlayer(economies, player, lastVisibleTurn, int.MaxValue);
            var other = ReplayEconomy.ForPlayer(economies, opponent, lastVisibleTurn, int.MaxValue);
            var row = own.Find(x => x.Day == economies[rowTurn].Day);

            var timing = ReplayEconomy.GetTiming(player == first ? 1 : 2, opponent == first ? 1 : 2);
            return ReplayEconomy.CalculateIncomeLead(row!.Day, row.TotalIncome, ReplayEconomy.TotalsByDay(other), timing);
        }

        [Test]
        public void TestLeadIsMeasuredAgainstTheOpponentsMidpoint()
        {
            var economies = turns(opening_day, opening_day, opening_day, (10000, 10000), (12000, 10000), (14000, 10000));
            var last = economies.Count - 1;

            //First player, day 5: 31000 against the midpoint of 19000 and 29000.
            Assert.That(leadAt(economies, 8, last), Is.EqualTo(31000 - 24000));

            //Second player, day 5: 29000 against the midpoint of 31000 and 45000.
            Assert.That(leadAt(economies, 9, last), Is.EqualTo(29000 - 38000));
        }

        [Test]
        public void TestLeadIsOmittedForTheFirstThreeDays()
        {
            var economies = turns((3000, 4000), (3000, 5000), (3000, 6000), (8000, 6000), (8000, 6000));
            var last = economies.Count - 1;

            for (int i = 0; i < 6; i++)
                Assert.That(leadAt(economies, i, last), Is.Null, $"Turn {i}");

            Assert.That(leadAt(economies, 6, last), Is.Not.Null);
            Assert.That(leadAt(economies, 7, last), Is.Not.Null);
        }

        [Test]
        public void TestLeadIsOmittedUntilTheOpponentsNextTurnIsReached()
        {
            var economies = turns(opening_day, opening_day, opening_day, (10000, 10000), (12000, 11000));

            //Showing turn 8: the second player's day 5 is in the replay but has not been reached.
            Assert.That(leadAt(economies, 8, 8), Is.Null);

            //The last turn of the game has no next opponent turn at all.
            Assert.That(leadAt(economies, 9, 9), Is.Null);
        }

        [Test]
        public void TestPlayersPaidAtTheSamePointCompareTheSameDay()
        {
            var opponentTotals = new Dictionary<int, long> { { 4, 20000 }, { 5, 30000 } };

            Assert.That(ReplayEconomy.CalculateIncomeLead(5, 34000, opponentTotals, OpponentTiming.Same), Is.EqualTo(4000));

            //Day 6 is past the end of the opponent's game.
            Assert.That(ReplayEconomy.CalculateIncomeLead(6, 40000, opponentTotals, OpponentTiming.Same), Is.Null);
        }

        [Test]
        public void TestTimingFollowsRoundOrder()
        {
            Assert.That(ReplayEconomy.GetTiming(1, 2), Is.EqualTo(OpponentTiming.After));
            Assert.That(ReplayEconomy.GetTiming(2, 1), Is.EqualTo(OpponentTiming.Before));
            Assert.That(ReplayEconomy.GetTiming(2, 2), Is.EqualTo(OpponentTiming.Same));
        }

        [Test]
        public void TestBuildsOnTheShownTurnStopAtTheShownAction()
        {
            var economies = turns(opening_day);
            economies[0].Builds.Add((0, "Infantry"));
            economies[0].Builds.Add((2, "Infantry"));
            economies[0].Builds.Add((5, "Recon"));

            var days = ReplayEconomy.ForPlayer(economies, first, 0, 2);

            Assert.That(days[0].BoughtUnits, Is.EqualTo(new List<(string, int)> { ("Infantry", 2) }));
        }
    }
}
