using System.Collections.Generic;
using System.Linq;
using AWBWApp.Game.API.Replay;
using AWBWApp.Game.API.Replay.Actions;
using AWBWApp.Game.UI.Tools;
using NUnit.Framework;

namespace AWBWApp.Game.Tests.StorageTests
{
    [TestFixture]
    public class TestFirstVehicles
    {
        private const long first = 10;
        private const long second = 20;

        private static bool isVehicle(string name) => name != "Infantry" && name != "Mech";

        /// <summary>
        /// A replay whose turns alternate first then second player, each turn buying the units given.
        /// </summary>
        private static ReplayData replay(params string[][] buildsPerTurn)
        {
            var data = new ReplayData();
            data.ReplayInfo.Players = new Dictionary<long, ReplayUser>
            {
                //Listed out of turn order, to check the description follows RoundOrder rather than the dictionary.
                { second, new ReplayUser { ID = second, RoundOrder = 2 } },
                { first, new ReplayUser { ID = first, RoundOrder = 1 } }
            };

            for (int i = 0; i < buildsPerTurn.Length; i++)
            {
                data.TurnData.Add(new TurnData
                {
                    Day = i / 2 + 1,
                    ActivePlayerID = i % 2 == 0 ? first : second,
                    Actions = buildsPerTurn[i].Select(x => (IReplayAction)new BuildUnitAction { NewUnit = new ReplayUnit { UnitName = x } }).ToList()
                });
            }

            return data;
        }

        [Test]
        public void TestFirstVehicleSkipsFootSoldiers()
        {
            var data = replay(
                new[] { "Infantry" }, new[] { "Infantry" },
                new[] { "Infantry", "Mech" }, new[] { "Infantry", "Recon", "Tank" },
                new[] { "Infantry", "B-Copter" }, new[] { "Artillery" });

            Assert.That(OpenerAnalyzerScreen.DescribeOpening(data, isVehicle), Is.EqualTo("D3 B-Copter vs D2 Recon"));
        }

        [Test]
        public void TestPlayerWithoutVehicle()
        {
            var data = replay(new[] { "Infantry" }, new[] { "T-Copter" }, new[] { "Mech" }, new string[0]);

            Assert.That(OpenerAnalyzerScreen.DescribeOpening(data, isVehicle), Is.EqualTo("No vehicle vs D1 T-Copter"));
        }
    }
}
