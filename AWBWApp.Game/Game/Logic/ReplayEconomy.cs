using System;
using System.Collections.Generic;
using System.Linq;
using AWBWApp.Game.API.Replay;
using AWBWApp.Game.API.Replay.Actions;
using AWBWApp.Game.Game.Building;
using AWBWApp.Game.Game.COs;

namespace AWBWApp.Game.Game.Logic
{
    /// <summary>
    /// What one turn did to its active player's economy.
    /// </summary>
    public class TurnEconomy
    {
        public long PlayerID;
        public int Day;

        /// <summary>
        /// Property income the player was paid at the start of this turn. Repairs and combat funds are not part of it.
        /// </summary>
        public int StartingIncome;

        /// <summary>
        /// Units bought this turn, in order, with the index of the action that bought each.
        /// </summary>
        public List<(int ActionIndex, string UnitName)> Builds = new List<(int, string)>();
    }

    /// <summary>
    /// One row of a player's economy table: a day they played, and their income up to it.
    /// </summary>
    public class PlayerEconomyDay
    {
        public int Day;
        public int StartingIncome;

        /// <summary>
        /// Property income paid to the player on this day and every day before it.
        /// </summary>
        public long TotalIncome;

        public List<(string UnitName, int Count)> BoughtUnits = new List<(string, int)>();
    }

    /// <summary>
    /// When the opponent being compared against is paid, relative to the player.
    /// </summary>
    public enum OpponentTiming
    {
        /// <summary>The opponent's turn on a day comes before the player's (the player is P2 to their P1).</summary>
        Before,

        /// <summary>The opponent's turn on a day comes after the player's (the player is P1 to their P2).</summary>
        After,

        /// <summary>Both are paid at the same point in the day: they are both P1, or both P2, of different games.</summary>
        Same
    }

    /// <summary>
    /// Each player's property income and unit purchases, day by day. Everything here is read from the replay's turn
    /// snapshots and actions, so it needs neither the map nor a replay controller.
    /// </summary>
    public static class ReplayEconomy
    {
        /// <summary>
        /// The income lead is left blank for days up to and including this one: the opening days are always a little
        /// uneven, and the lead says nothing useful about them.
        /// </summary>
        public const int LEAD_OMITTED_DAYS = 3;

        /// <summary>
        /// One entry per turn of the replay, indexed by turn index.
        /// </summary>
        public static List<TurnEconomy> FromReplay(ReplayData data, BuildingStorage buildingStorage, COStorage coStorage)
        {
            var context = new ReplaySetupContext(buildingStorage, coStorage, data.ReplayInfo.Players, data.ReplayInfo.FundsPerBuilding);
            var economies = new List<TurnEconomy>(data.TurnData.Count);

            for (int i = 0; i < data.TurnData.Count; i++)
            {
                var turn = data.TurnData[i];
                context.SetupForTurn(turn, i);

                var economy = new TurnEconomy
                {
                    PlayerID = turn.ActivePlayerID,
                    Day = turn.Day,
                    StartingIncome = context.PropertyValuesForPlayers[turn.ActivePlayerID]
                };

                if (turn.Actions != null)
                {
                    for (int j = 0; j < turn.Actions.Count; j++)
                    {
                        if (turn.Actions[j] is BuildUnitAction build)
                            economy.Builds.Add((j, build.NewUnit.UnitName));
                    }
                }

                economies.Add(economy);
            }

            return economies;
        }

        /// <summary>
        /// Each player's first bought unit that <paramref name="isVehicle"/> accepts, and the day they bought it. A player
        /// who never bought one is left out. Reads only the build actions, so it is much cheaper than <see cref="FromReplay"/>.
        /// </summary>
        public static Dictionary<long, (int Day, string UnitName)> FirstVehicles(ReplayData data, Func<string, bool> isVehicle)
        {
            var firsts = new Dictionary<long, (int Day, string UnitName)>();

            foreach (var turn in data.TurnData)
            {
                if (turn.Actions == null || firsts.ContainsKey(turn.ActivePlayerID))
                    continue;

                foreach (var action in turn.Actions)
                {
                    if (action is BuildUnitAction build && isVehicle(build.NewUnit.UnitName))
                    {
                        firsts[turn.ActivePlayerID] = (turn.Day, build.NewUnit.UnitName);
                        break;
                    }
                }

                if (firsts.Count == data.ReplayInfo.Players.Count)
                    break;
            }

            return firsts;
        }

        /// <summary>
        /// A player's rows, covering the replay up to and including action <paramref name="lastActionIndex"/> of turn
        /// <paramref name="lastTurnIndex"/>. Pass the last turn and <see cref="int.MaxValue"/> to cover the whole game.
        /// </summary>
        public static List<PlayerEconomyDay> ForPlayer(IReadOnlyList<TurnEconomy> economies, long playerID, int lastTurnIndex, int lastActionIndex)
        {
            var days = new List<PlayerEconomyDay>();
            long total = 0;

            for (int i = 0; i <= lastTurnIndex && i < economies.Count; i++)
            {
                var economy = economies[i];
                if (economy.PlayerID != playerID)
                    continue;

                total += economy.StartingIncome;

                //The turn being shown only counts the builds that have happened so far.
                var builds = i == lastTurnIndex ? economy.Builds.Where(x => x.ActionIndex <= lastActionIndex) : economy.Builds;

                var day = new PlayerEconomyDay { Day = economy.Day, StartingIncome = economy.StartingIncome, TotalIncome = total };

                foreach (var build in builds)
                {
                    var existing = day.BoughtUnits.FindIndex(x => x.UnitName == build.UnitName);
                    if (existing >= 0)
                        day.BoughtUnits[existing] = (build.UnitName, day.BoughtUnits[existing].Count + 1);
                    else
                        day.BoughtUnits.Add((build.UnitName, 1));
                }

                days.Add(day);
            }

            return days;
        }

        public static OpponentTiming GetTiming(int ownRoundOrder, int opponentRoundOrder)
        {
            if (ownRoundOrder == opponentRoundOrder)
                return OpponentTiming.Same;

            return opponentRoundOrder < ownRoundOrder ? OpponentTiming.Before : OpponentTiming.After;
        }

        /// <summary>
        /// How far the player's total income on <paramref name="day"/> is ahead of the opponent's.
        /// The opponent's total jumps on each of their turns, so when they are paid at a different point in the day the
        /// player's total is measured against the midpoint of the opponent's totals either side of the player's turn.
        /// When both are paid at the same point, it is measured against the opponent's total for the same day.
        /// </summary>
        /// <param name="opponentTotalsByDay">The opponent's total income after each day they have played, as far as it is known.</param>
        /// <returns>Null in the opening days, and when an opponent total it needs is not known.</returns>
        public static long? CalculateIncomeLead(int day, long ownTotal, IReadOnlyDictionary<int, long> opponentTotalsByDay, OpponentTiming timing)
        {
            if (day <= LEAD_OMITTED_DAYS)
                return null;

            long? totalAfter(int d) => d <= 0 ? 0 : opponentTotalsByDay.TryGetValue(d, out var total) ? total : null;

            switch (timing)
            {
                case OpponentTiming.Same:
                    return ownTotal - totalAfter(day);

                case OpponentTiming.Before:
                {
                    var previous = totalAfter(day);
                    var next = totalAfter(day + 1);
                    //Doubled so that the midpoint stays a whole number until the end.
                    return previous.HasValue && next.HasValue ? (2 * ownTotal - previous.Value - next.Value) / 2 : null;
                }

                default:
                {
                    var previous = totalAfter(day - 1);
                    var next = totalAfter(day);
                    return previous.HasValue && next.HasValue ? (2 * ownTotal - previous.Value - next.Value) / 2 : null;
                }
            }
        }

        public static Dictionary<int, long> TotalsByDay(IEnumerable<PlayerEconomyDay> days) => days.ToDictionary(x => x.Day, x => x.TotalIncome);
    }
}
