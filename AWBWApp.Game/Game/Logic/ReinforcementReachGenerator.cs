using System.Collections.Generic;
using AWBWApp.Game.Game.COs;
using osu.Framework.Bindables;
using osu.Framework.Graphics.Primitives;

namespace AWBWApp.Game.Game.Logic
{
    /// <summary>
    /// Works out, for every tile, which player could put a freshly built unit on it soonest and by how
    /// large a margin over the runner up.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is derived state in the same sense fog is: nothing is stored on an action and nothing is
    /// undone. <see cref="Generate"/> reads whatever the map currently holds and replaces the field
    /// wholesale, which is what keeps it clear of <c>GoToPreviousAction</c>.
    /// </para>
    /// <para>
    /// Unlike the one-move range display in <see cref="GameMap"/>, the search here counts <em>whole
    /// turns</em>. Its state per tile is a pair — the turn the tile is reached on, and the movement
    /// spent during that turn — compared lexicographically. Packing that pair as
    /// <c>turns * (range + 1) + spent</c> keeps it a single integer that only ever increases along an
    /// edge, so an ordinary priority queue is still a correct Dijkstra.
    /// </para>
    /// </remarks>
    public class ReinforcementReachGenerator
    {
        /// <summary>
        /// Margin at or below which a tile counts as neutral ground — close enough to a dead heat that
        /// both sides can still argue over it. It is both where the seam is outlined and where the
        /// measurement of <see cref="ReinforcementReachTile.NeutralDistance"/> starts, which is why it
        /// is defined once here rather than separately in the drawable.
        /// </summary>
        public const float NEUTRAL_MARGIN = 0.5f;

        /// <summary>
        /// Whether <paramref name="margin"/> is close enough to a dead heat to count as neutral ground.
        /// </summary>
        /// <remarks>
        /// Compared with a tolerance rather than outright, because an exact tie is a thing that really
        /// happens and single precision does not always say so. An arrival is <c>turns - 1 + spent /
        /// range</c>, so two players half a turn apart — one tank move of 6 reaching a tile with 1 point
        /// spent against 4 — have a true margin of exactly 0.5, and the subtraction lands on 0.5000001.
        /// A plain <c>&lt;=</c> then reads that tile as settled, when it is the most contested kind of
        /// ground there is.
        /// <para>
        /// The tolerance cannot swallow a real distinction. A margin is a difference of two arrivals,
        /// so it moves in steps of a whole move's fraction — at least a ninth of a turn for the fastest
        /// thing on the board, and a sixth for a tank. Anything genuinely past the threshold is past it
        /// by a hundred times this.
        /// </para>
        /// </remarks>
        public static bool IsNeutralMargin(float margin) => margin <= NEUTRAL_MARGIN + 1e-4f;

        /// <summary>
        /// Whether a tile is neutral ground — close enough to a dead heat that both sides can still
        /// argue over it, and so drawn as nobody's with the frontline running around it.
        /// </summary>
        /// <remarks>
        /// Two conditions, because arrival is measured in two units and they do not answer the same
        /// question.
        /// <para>
        /// <b>The same whole turn.</b> A player contests a tile by having a unit standing on it, and a
        /// turn is when that happens. Two tanks that both arrive on turn 3 are both there on turn 3,
        /// whatever either had left over on the way in — so the tile is neutral however wide the
        /// fractional margin. Leaving this out was a real misreading: on Operation Mincemeat, Blue Moon
        /// arrived at 2.33 and Orange Star at 3.00, a margin of 0.67, and the tile was drawn as settled
        /// Blue Moon even though Orange Star could put a tank on it the same turn.
        /// </para>
        /// <para>
        /// <b>Or within <see cref="NEUTRAL_MARGIN"/>.</b> The turn is a coarse unit, and two players
        /// can land either side of a turn boundary while being a hair apart — 1.98 against 2.02 is
        /// turn 2 against turn 3 and plainly still a frontline. The fractional margin catches those.
        /// </para>
        /// <para>
        /// The fraction is still what decides <see cref="ReinforcementReachTile.OwnerID"/>, which is
        /// the job it is good at: of two players arriving on the same turn, the one with movement to
        /// spare is the one genuinely better placed. It simply is not what decides whether anybody else
        /// has a say.
        /// </para>
        /// </remarks>
        public static bool IsContested(ReinforcementReachTile tile)
        {
            if (tile.RunnerUpTurn != int.MaxValue && tile.ArrivalTurn == tile.RunnerUpTurn)
                return true;

            return IsNeutralMargin(tile.Margin);
        }

        public readonly Bindable<ReinforcementReachTile[,]> Reach = new Bindable<ReinforcementReachTile[,]>();

        private readonly GameMap map;

        public ReinforcementReachGenerator(GameMap map)
        {
            this.map = map;
            Reach.Value = new ReinforcementReachTile[map.MapSize.X, map.MapSize.Y];
        }

        /// <summary>
        /// Blanks the field, leaving every tile owned by nobody.
        /// </summary>
        public void Clear()
        {
            Reach.Value = createEmptyField();
            Reach.TriggerChange();
        }

        /// <summary>
        /// Rebuilds the whole field.
        /// </summary>
        /// <param name="moveType">The movement type of the unit being measured.</param>
        /// <param name="players">Each player's production buildings, and ferries, for that unit.</param>
        /// <param name="pipeSeamsAsPlains">
        /// Cost intact pipe seams as plains. Seams are walls a player can choose to break, and on maps
        /// built around that the route they would open is the one worth seeing.
        /// </param>
        public void Generate(MovementType moveType, IReadOnlyList<ReinforcementReachPlayer> players, bool pipeSeamsAsPlains = false)
        {
            var size = map.MapSize;
            var tiles = createEmptyField();

            var scores = new float[size.X, size.Y];
            var turns = new int[size.X, size.Y];

            foreach (var player in players)
            {
                if (player.MovementRange < 1 || player.Sources.Count <= 0)
                    continue;

                var seeds = new List<ReachSeed>();

                foreach (var source in player.Sources)
                    seeds.Add(new ReachSeed(source, 0));

                if (player.Transports.Count > 0)
                {
                    //A ferry can only be worked out against a field, and the only field available is the
                    //one the unit walks. So: walk first, work out where the walk and each transport can
                    //meet, then search again with the drop points added as further starting points. The
                    //second search still carries the original sources, so it can only improve on the first.
                    search(moveType, player.MovementRange, player.DayToDay, seeds, pipeSeamsAsPlains, scores, turns);
                    addTransportDropSeeds(moveType, player, pipeSeamsAsPlains, turns, seeds);
                }

                search(moveType, player.MovementRange, player.DayToDay, seeds, pipeSeamsAsPlains, scores, turns);

                for (int x = 0; x < size.X; x++)
                {
                    for (int y = 0; y < size.Y; y++)
                    {
                        var score = scores[x, y];
                        if (float.IsPositiveInfinity(score))
                            continue;

                        ref var tile = ref tiles[x, y];

                        if (score < tile.Arrival)
                        {
                            //Whoever held the tile is now the runner up, so the margin is measured against them.
                            tile.Margin = tile.Arrival - score;
                            tile.RunnerUpTurn = tile.ArrivalTurn;
                            tile.Arrival = score;
                            tile.ArrivalTurn = turns[x, y];
                            tile.OwnerID = player.PlayerID;
                        }
                        else if (score - tile.Arrival < tile.Margin)
                        {
                            tile.Margin = score - tile.Arrival;
                            tile.RunnerUpTurn = turns[x, y];
                        }
                    }
                }
            }

            addNeutralDistances(moveType, players, pipeSeamsAsPlains, tiles);

            Reach.Value = tiles;
            Reach.TriggerChange();
        }

        /// <summary>
        /// Measures every tile's distance back to the nearest neutral ground, in the owner's own moves.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This can only run once every player has been searched, because neutral ground is defined by
        /// the comparison between them: it is where no one player is clearly ahead. So the frontline is
        /// found first and then walked outwards from, rather than the other way round.
        /// </para>
        /// <para>
        /// It is one search per player, seeded at every neutral tile at once, and a tile takes the
        /// answer from its own owner's search. That is what makes the unit the ruler — a tile four
        /// plains from the front is nearer to it than a tile four mountains from it, and a slower CO
        /// measures a longer way back.
        /// </para>
        /// <para>
        /// A map with no neutral ground at all — one surviving player, or two sealed away from each
        /// other — has no front to measure from, so every tile keeps its infinity and the overlay reads
        /// it as settled ground. Nothing is contested, so nothing is drawn as contested.
        /// </para>
        /// </remarks>
        private void addNeutralDistances(MovementType moveType, IReadOnlyList<ReinforcementReachPlayer> players, bool pipeSeamsAsPlains, ReinforcementReachTile[,] tiles)
        {
            var size = map.MapSize;
            var seeds = new List<ReachSeed>();

            for (int x = 0; x < size.X; x++)
            {
                for (int y = 0; y < size.Y; y++)
                {
                    if (tiles[x, y].OwnerID.HasValue && IsContested(tiles[x, y]))
                        seeds.Add(new ReachSeed(new Vector2I(x, y), 0));
                }
            }

            if (seeds.Count <= 0)
                return;

            var scores = new float[size.X, size.Y];
            var turns = new int[size.X, size.Y];

            foreach (var player in players)
            {
                if (player.MovementRange < 1 || player.Sources.Count <= 0)
                    continue;

                search(moveType, player.MovementRange, player.DayToDay, seeds, pipeSeamsAsPlains, scores, turns);

                for (int x = 0; x < size.X; x++)
                {
                    for (int y = 0; y < size.Y; y++)
                    {
                        if (tiles[x, y].OwnerID != player.PlayerID)
                            continue;

                        tiles[x, y].NeutralDistance = scores[x, y];
                    }
                }
            }
        }

        /// <summary>
        /// Adds a starting point for every tile a transport could set the unit down on.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A trip is two legs, because the transport is free to go and fetch the unit rather than wait
        /// to be walked to. Leg one is the empty transport reaching a tile; leg two is the loaded
        /// transport carrying on from wherever it took the unit aboard. The pickup tile is therefore
        /// <em>any</em> tile the transport can reach that the unit can also reach the side of, and the
        /// turn it happens on is the later of the two arrivals, since both have to be there.
        /// </para>
        /// <para>
        /// Leg two is a single search seeded at every pickup tile at its own turn, which is why a
        /// transport parked miles from the nearest base is still worth something: it sails over, picks
        /// up, and sails back.
        /// </para>
        /// <para>
        /// A unit put ashore cannot move again until the turn after, so each drop point starts with its
        /// turn already used up, exactly as a unit that has just been unloaded would.
        /// </para>
        /// <para>
        /// One hop only. A unit is not carried to a second ferry and taken further, because a second
        /// pass would need the first pass's drop turns and the gain is small next to the complication.
        /// </para>
        /// </remarks>
        private void addTransportDropSeeds(MovementType moveType, ReinforcementReachPlayer player, bool pipeSeamsAsPlains, int[,] walkTurns, List<ReachSeed> seeds)
        {
            var size = map.MapSize;

            var ferryScores = new float[size.X, size.Y];
            var ferryTurns = new int[size.X, size.Y];
            var loadedScores = new float[size.X, size.Y];
            var loadedTurns = new int[size.X, size.Y];

            var pickups = new List<ReachSeed>();

            foreach (var transport in player.Transports)
            {
                if (transport.MovementRange < 1)
                    continue;

                //Leg one, empty. Searching with the transport's own movement type is what keeps a lander
                //inside the water it is already floating in: that water is simply the only place that
                //movement type can go, so no rule about connected seas is needed.
                search(transport.MovementType, transport.MovementRange, player.DayToDay,
                    new[] { new ReachSeed(transport.Position, 0) }, pipeSeamsAsPlains, ferryScores, ferryTurns);

                pickups.Clear();

                for (int x = 0; x < size.X; x++)
                {
                    for (int y = 0; y < size.Y; y++)
                    {
                        var ferry = ferryTurns[x, y];

                        if (ferry == int.MaxValue)
                            continue;

                        var board = boardingTurn(new Vector2I(x, y), walkTurns);

                        if (board < 0)
                            continue;

                        pickups.Add(new ReachSeed(new Vector2I(x, y), ferry > board ? ferry : board));
                    }
                }

                if (pickups.Count <= 0)
                    continue;

                //Leg two, loaded. Each pickup is seeded with its turn already spent, so the transport
                //sails from the turn after it takes the unit aboard.
                search(transport.MovementType, transport.MovementRange, player.DayToDay, pickups, pipeSeamsAsPlains, loadedScores, loadedTurns);

                for (int x = 0; x < size.X; x++)
                {
                    for (int y = 0; y < size.Y; y++)
                    {
                        if (loadedTurns[x, y] == int.MaxValue)
                            continue;

                        addDropSeedsAround(new Vector2I(x, y), moveType, player, pipeSeamsAsPlains, loadedTurns[x, y], seeds);
                    }
                }
            }
        }

        /// <summary>
        /// A unit steps off onto a neighbouring tile it can stand on, so each tile the transport reaches
        /// offers up to four places to be put down.
        /// </summary>
        private void addDropSeedsAround(Vector2I position, MovementType moveType, ReinforcementReachPlayer player, bool pipeSeamsAsPlains, int arrivalTurn, List<ReachSeed> seeds)
        {
            addDropSeed(position + new Vector2I(1, 0), moveType, player, pipeSeamsAsPlains, arrivalTurn, seeds);
            addDropSeed(position + new Vector2I(-1, 0), moveType, player, pipeSeamsAsPlains, arrivalTurn, seeds);
            addDropSeed(position + new Vector2I(0, 1), moveType, player, pipeSeamsAsPlains, arrivalTurn, seeds);
            addDropSeed(position + new Vector2I(0, -1), moveType, player, pipeSeamsAsPlains, arrivalTurn, seeds);
        }

        private void addDropSeed(Vector2I position, MovementType moveType, ReinforcementReachPlayer player, bool pipeSeamsAsPlains, int arrivalTurn, List<ReachSeed> seeds)
        {
            if (!map.TryGetMoveCost(position, moveType, player.DayToDay, out var cost, pipeSeamsAsPlains))
                return;

            if (cost > player.MovementRange)
                return;

            seeds.Add(new ReachSeed(position, arrivalTurn));
        }

        /// <summary>
        /// The earliest turn the unit could step aboard a transport standing on <paramref name="position"/>,
        /// which is the turn it reaches a tile beside that one — stepping aboard from there is the rest
        /// of that same turn's move.
        /// </summary>
        /// <returns>-1 when the unit cannot walk to that tile's side at all.</returns>
        private int boardingTurn(Vector2I position, int[,] walkTurns)
        {
            var best = int.MaxValue;

            best = bestOf(best, position, walkTurns);
            best = bestOf(best, position + new Vector2I(1, 0), walkTurns);
            best = bestOf(best, position + new Vector2I(-1, 0), walkTurns);
            best = bestOf(best, position + new Vector2I(0, 1), walkTurns);
            best = bestOf(best, position + new Vector2I(0, -1), walkTurns);

            return best == int.MaxValue ? -1 : best;
        }

        private int bestOf(int best, Vector2I position, int[,] walkTurns)
        {
            if (position.X < 0 || position.Y < 0 || position.X >= walkTurns.GetLength(0) || position.Y >= walkTurns.GetLength(1))
                return best;

            var turns = walkTurns[position.X, position.Y];

            return turns < best ? turns : best;
        }

        private ReinforcementReachTile[,] createEmptyField()
        {
            var size = map.MapSize;
            var tiles = new ReinforcementReachTile[size.X, size.Y];

            for (int x = 0; x < size.X; x++)
            {
                for (int y = 0; y < size.Y; y++)
                {
                    tiles[x, y].Arrival = float.PositiveInfinity;
                    tiles[x, y].Margin = float.PositiveInfinity;
                    tiles[x, y].ArrivalTurn = int.MaxValue;
                    tiles[x, y].RunnerUpTurn = int.MaxValue;
                    tiles[x, y].NeutralDistance = float.PositiveInfinity;
                }
            }

            return tiles;
        }

        /// <summary>
        /// Fills <paramref name="scores"/> with the fractional turn each tile is reached on, and
        /// <paramref name="turnsOut"/> with the whole turn, leaving both at their unreachable values
        /// where the search never arrives.
        /// </summary>
        private void search(MovementType moveType, int range, COPower dayToDay, IReadOnlyList<ReachSeed> seeds, bool pipeSeamsAsPlains, float[,] scores, int[,] turnsOut)
        {
            var size = map.MapSize;

            for (int x = 0; x < size.X; x++)
            {
                for (int y = 0; y < size.Y; y++)
                {
                    scores[x, y] = float.PositiveInfinity;
                    turnsOut[x, y] = int.MaxValue;
                }
            }

            var visited = new HashSet<Vector2I>();
            var queue = new PriorityQueue<Vector2I, int>();

            void tryEnqueue(Vector2I next, int fromTurns, int fromSpent)
            {
                if (visited.Contains(next))
                    return;

                if (!map.TryGetMoveCost(next, moveType, dayToDay, out var cost, pipeSeamsAsPlains))
                    return;

                //A tile a whole turn's movement cannot pay for is unreachable, not merely slow.
                if (cost > range)
                    return;

                int turns;
                int spent;

                if (fromSpent + cost <= range)
                {
                    turns = fromTurns;
                    spent = fromSpent + cost;
                }
                else
                {
                    turns = fromTurns + 1;
                    spent = cost;
                }

                queue.Enqueue(next, turns * (range + 1) + spent);
            }

            //Every start is seeded with its turn already spent. For a production building that is turn 0,
            //because a unit cannot move on the turn it is built; for a unit just set down by a transport
            //it is the turn it came ashore. Either way the first step out lands in the turn after.
            foreach (var seed in seeds)
                queue.Enqueue(seed.Position, seed.Turn * (range + 1) + range);

            while (queue.TryDequeue(out var position, out var key))
            {
                if (!visited.Add(position))
                    continue;

                var turns = key / (range + 1);
                var spent = key - turns * (range + 1);

                scores[position.X, position.Y] = turns - 1 + (float)spent / range;
                turnsOut[position.X, position.Y] = turns;

                tryEnqueue(position + new Vector2I(1, 0), turns, spent);
                tryEnqueue(position + new Vector2I(-1, 0), turns, spent);
                tryEnqueue(position + new Vector2I(0, 1), turns, spent);
                tryEnqueue(position + new Vector2I(0, -1), turns, spent);
            }
        }

        private readonly struct ReachSeed
        {
            public readonly Vector2I Position;

            /// <summary>
            /// The turn the unit is standing here with that turn's move already gone.
            /// </summary>
            public readonly int Turn;

            public ReachSeed(Vector2I position, int turn)
            {
                Position = position;
                Turn = turn;
            }
        }
    }
}
