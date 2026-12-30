using AWBWApp.Game.API.Replay;
using AWBWApp.Game.Game.Logic;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Testing;

namespace AWBWApp.Game.Tests.Visual.Logic
{
    /// <summary>
    /// Checks the reinforcement reach field against a map simple enough to work out by hand.
    /// </summary>
    /// <remarks>
    /// The arithmetic matters more than the picture here. On flat ground a Tank spends one point a
    /// tile and has six a turn, so the turn a tile falls in — and the fraction of a turn inside it —
    /// is fully determined, which is what makes these exact assertions fair rather than brittle.
    /// </remarks>
    public partial class TestSceneReinforcementReach : BaseActionsTestScene
    {
        private const int orange_star_base = 39;
        private const int blue_moon_base = 44;

        /// <summary>
        /// An intact vertical pipe seam. Its only movement cost entry is <c>Pipe</c>, so nothing on
        /// treads can enter one until it is broken.
        /// </summary>
        private const int vertical_pipe_seam = 114;

        /// <summary>
        /// Open sea. Only <c>Sea</c>, <c>Lander</c> and <c>Air</c> can cross it, which is what makes it
        /// a wall to everything the overlay measures on the ground.
        /// </summary>
        private const short sea = 28;

        /// <summary>
        /// Wide enough that a Tank needs two turns to cross: bases sit at x = 0 and x = 12, six tiles
        /// of movement apart from the midpoint at x = 6.
        /// </summary>
        private const int map_width = 13;

        private const int map_height = 5;
        private const int base_row = 2;

        [Resolved]
        private AWBWConfigManager configManager { get; set; }

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("Load two base map", () => loadTwoBaseMap());
            AddStep("Measure tanks", () =>
            {
                configManager.GetBindable<string>(AWBWSetting.ReinforcementReachUnit).Value = "Tank";
                //Settings outlive a single test, so this is reset rather than assumed.
                configManager.GetBindable<bool>(AWBWSetting.ReinforcementReachPipeSeamsAsPlains).Value = false;
                configManager.GetBindable<ReinforcementReachTransports>(AWBWSetting.ReinforcementReachTransports).Value = ReinforcementReachTransports.None;
                configManager.GetBindable<bool>(AWBWSetting.ReplayShowReinforcementReach).Value = true;
            });
            AddUntilStep("Wait for the field", () => ReplayController.Map.GetReinforcementReachAt(new Vector2I(0, base_row)).OwnerID.HasValue);
        }

        [Test]
        public void TestOwnershipFollowsTheNearerBase()
        {
            AddAssert("Left base belongs to player 0", () => ownerAt(0) == 0);
            AddAssert("Right base belongs to player 1", () => ownerAt(map_width - 1) == 1);
            AddAssert("A third of the way across is still player 0's", () => ownerAt(3) == 0);
            AddAssert("Two thirds across is player 1's", () => ownerAt(map_width - 4) == 1);
        }

        [Test]
        public void TestArrivalCountsWholeTurnsAndTheFractionInside()
        {
            //A unit cannot move the turn it is built, so its own base reads 0 and the first step out
            //of it lands in turn 1.
            AddAssert("Its own base reads 0", () => approximately(arrivalAt(0), 0f));

            //Three tiles out of six spent, inside the first turn.
            AddAssert("Three tiles out reads half a turn", () => approximately(arrivalAt(3), 0.5f));

            //The exact edge of what one turn of movement pays for.
            AddAssert("Six tiles out reads a whole turn", () => approximately(arrivalAt(6), 1f));

            //Every tile on the bases' own row is within one turn of one end or the other, so the spill
            //into a second turn has to be looked for off that row. The far corner of the middle column
            //is eight tiles from either base: six in the first turn, two in the second.
            AddAssert("The middle of the top row spills into turn two", () => approximately(arrivalAt(map_width / 2, 0), 1f + 2f / 6f));
        }

        [Test]
        public void TestMarginIsZeroOnTheSeamAndWidestAtTheBases()
        {
            AddAssert("The midpoint is a dead heat", () => approximately(marginAt(map_width / 2), 0f));

            //Player 1 needs two turns and all of the second one to cross the whole map.
            AddAssert("A base is two clear turns ahead", () => approximately(marginAt(0), 2f));

            AddAssert("The seam is the tightest tile on the row", () =>
            {
                var seam = marginAt(map_width / 2);

                for (int x = 0; x < map_width; x++)
                {
                    if (x != map_width / 2 && marginAt(x) < seam)
                        return false;
                }

                return true;
            });
        }

        /// <summary>
        /// The whole turn each side arrives on, which is half of what decides whether a tile is
        /// contested.
        /// </summary>
        /// <remarks>
        /// This map is too symmetric to produce the case the rule exists for — two players arriving on
        /// the same turn with a wide margin between them, which needs an asymmetric approach like
        /// Operation Mincemeat's. <c>TestReinforcementReachMargin</c> covers the rule itself; what is
        /// worth pinning here is that the numbers reach the tile at all, since the search has always
        /// computed them and they used to be thrown away.
        /// </remarks>
        [Test]
        public void TestArrivalTurnsAreCarriedOntoTheTile()
        {
            //An arrival is turns - 1 + spent / range with spent never zero, so the whole turn is always
            //the arrival rounded up. That ties the field to the same search rather than to a guess.
            AddAssert("Every turn is its own arrival rounded up", () =>
            {
                for (int x = 0; x < map_width; x++)
                {
                    var tile = tileAt(x);

                    if (float.IsPositiveInfinity(tile.Arrival))
                        continue;

                    if (tile.ArrivalTurn != (int)System.MathF.Ceiling(tile.Arrival))
                        return false;
                }

                return true;
            });

            AddAssert("Both sides reach the seam on the same turn",
                () => tileAt(map_width / 2).ArrivalTurn == tileAt(map_width / 2).RunnerUpTurn);

            AddAssert("A base is reached by its owner well before anyone else",
                () => tileAt(0).RunnerUpTurn > tileAt(0).ArrivalTurn);

            //A severed map leaves each half owned outright, with no second player to compare against.
            //That is the case the int.MaxValue guard in IsContested exists for, so it is worth knowing
            //the generator really does leave it there rather than a 0 that would compare equal.
            AddStep("Wall the middle with pipe seams", () => loadTwoBaseMap(map_width / 2));
            AddUntilStep("Wait for the field", () => ownerAt(0).HasValue);

            AddAssert("Nobody is a runner up on a severed map",
                () => tileAt(3).RunnerUpTurn == int.MaxValue && tileAt(map_width - 4).RunnerUpTurn == int.MaxValue);

            AddAssert("And so neither half is contested",
                () => !ReinforcementReachGenerator.IsContested(tileAt(3)) && !ReinforcementReachGenerator.IsContested(tileAt(map_width - 4)));
        }

        /// <summary>
        /// The overlay's strength comes from this rather than from the margin, so it is worth pinning
        /// to exact numbers: a tile reads how many of the measured unit's moves it is behind the front.
        /// </summary>
        [Test]
        public void TestNeutralDistanceCountsMovesBackFromTheFront()
        {
            AddAssert("The middle is the front itself", () => approximately(neutralAt(map_width / 2), 0f));

            //Neutral ground is everything within half a turn of a dead heat, which on this map is the
            //three middle columns. A base is therefore five plains from the nearest of them, and a Tank
            //spends five of its six points getting there.
            AddAssert("A base is five sixths of a move back", () => approximately(neutralAt(0), 5f / 6f));
            AddAssert("Two tiles out of the front costs a third of a move", () => approximately(neutralAt(3), 2f / 6f));

            AddAssert("Falling back raises the count", () => neutralAt(0) > neutralAt(3) && neutralAt(3) > neutralAt(map_width / 2));
        }

        /// <summary>
        /// With nobody to contest, there is no front to measure from, and the overlay reads the whole
        /// map as settled rather than as one long frontline.
        /// </summary>
        [Test]
        public void TestNoFrontLeavesNothingToMeasureFrom()
        {
            AddStep("Leave one player on the map", () => loadTwoBaseMap(secondBase: false));
            AddUntilStep("Wait for the field", () => ownerAt(0).HasValue);

            AddAssert("Its own base has no front", () => float.IsPositiveInfinity(neutralAt(0)));
            AddAssert("Nor does the far side", () => float.IsPositiveInfinity(neutralAt(map_width - 1)));
        }

        [Test]
        public void TestPipeSeamsCanBeTreatedAsPlains()
        {
            AddStep("Wall the middle with pipe seams", () => loadTwoBaseMap(map_width / 2));
            AddUntilStep("Wait for the field", () => ownerAt(0).HasValue);

            AddAssert("An intact wall cannot be entered", () => !ownerAt(map_width / 2).HasValue);

            //The wall cuts the map in two, so neither player ever reaches the other's half and nothing
            //on either side is contested.
            AddAssert("The left half is player 0's alone", () => ownerAt(3) == 0 && float.IsPositiveInfinity(marginAt(3)));
            AddAssert("The right half is player 1's alone", () => ownerAt(map_width - 4) == 1 && float.IsPositiveInfinity(marginAt(map_width - 4)));

            AddStep("Treat seams as plains", () => configManager.GetBindable<bool>(AWBWSetting.ReinforcementReachPipeSeamsAsPlains).Value = true);
            AddUntilStep("Wait for the wall to open", () => ownerAt(map_width / 2).HasValue);

            //Opened up, the wall column costs exactly what the plains either side of it cost, which puts
            //it a full turn from both bases.
            AddAssert("The wall now costs a plain", () => approximately(arrivalAt(map_width / 2), 1f));
            AddAssert("The middle is contested again", () => approximately(marginAt(map_width / 2), 0f));
        }

        [Test]
        public void TestTransportsCarryUnitsAcrossWater()
        {
            AddStep("Cut the map with a channel", () => loadTwoBaseMap(seaColumn: map_width / 2, landerAt: new Vector2I(map_width / 2, base_row), secondBase: false));
            AddUntilStep("Wait for the field", () => ownerAt(0).HasValue);

            //Treads cannot swim, so until the lander is allowed to help, the channel is the end of the
            //line and nothing beyond it belongs to anybody.
            AddAssert("The far bank is unreached", () => !ownerAt(map_width / 2 + 1).HasValue);

            AddStep("Allow naval transports", () => configManager.GetBindable<ReinforcementReachTransports>(AWBWSetting.ReinforcementReachTransports).Value = ReinforcementReachTransports.NavalOnly);
            AddUntilStep("Wait for the ferry", () => ownerAt(map_width / 2 + 1) == 0);

            //Boarding costs a turn, the crossing costs another, and the unit comes ashore unable to move
            //until the turn after that — so the far bank cannot be cheaper than the near one.
            AddAssert("The crossing costs turns", () => arrivalAt(map_width / 2 + 1) > arrivalAt(map_width / 2 - 1));

            AddStep("Forbid transports again", () => configManager.GetBindable<ReinforcementReachTransports>(AWBWSetting.ReinforcementReachTransports).Value = ReinforcementReachTransports.None);
            AddUntilStep("The far bank is given up", () => !ownerAt(map_width / 2 + 1).HasValue);
        }

        /// <summary>
        /// A transport is not a bridge fixed where it happens to be standing. It can sail over, take a
        /// unit aboard and sail back, so a pickup can happen anywhere it and the unit can both get to.
        /// </summary>
        [Test]
        public void TestTransportsSailToFetchTheUnit()
        {
            //Three columns wide, with the lander in the middle one, so nothing can walk to the tile the
            //lander is actually on. A ferry measured only from where it starts is no use here.
            AddStep("Cut the map with a wide channel", () => loadTwoBaseMap(seaColumn: map_width / 2 - 1, seaWidth: 3, landerAt: new Vector2I(map_width / 2, base_row), secondBase: false));
            AddUntilStep("Wait for the field", () => ownerAt(0).HasValue);

            AddAssert("The far bank is unreached", () => !ownerAt(map_width / 2 + 2).HasValue);

            AddStep("Allow naval transports", () => configManager.GetBindable<ReinforcementReachTransports>(AWBWSetting.ReinforcementReachTransports).Value = ReinforcementReachTransports.NavalOnly);
            AddUntilStep("Wait for the ferry", () => ownerAt(map_width / 2 + 2) == 0);

            //A tank is at the near bank on turn 1 and the lander is alongside it on turn 1 too, so it is
            //aboard then, across on turn 2, and ashore unable to move for the rest of it.
            AddAssert("The far bank costs the crossing", () => approximately(arrivalAt(map_width / 2 + 2), 2f));
        }

        [Test]
        public void TestTransportsOnlyCarryWhatTheyCanHold()
        {
            AddStep("Cut the map with a channel", () => loadTwoBaseMap(seaColumn: map_width / 2, blackBoatAt: new Vector2I(map_width / 2, base_row), secondBase: false));
            AddStep("Allow naval transports", () => configManager.GetBindable<ReinforcementReachTransports>(AWBWSetting.ReinforcementReachTransports).Value = ReinforcementReachTransports.NavalOnly);
            AddUntilStep("Wait for the field", () => ownerAt(0).HasValue);

            //A black boat takes foot soldiers only, so it is no help at all to a tank.
            AddAssert("A black boat will not take a tank", () => !ownerAt(map_width / 2 + 1).HasValue);

            AddStep("Measure infantry", () => configManager.GetBindable<string>(AWBWSetting.ReinforcementReachUnit).Value = "Infantry");
            AddUntilStep("Infantry get a lift", () => ownerAt(map_width / 2 + 1) == 0);
        }

        [Test]
        public void TestFieldClearsWhenSwitchedOff()
        {
            AddStep("Hide the overlay", () => configManager.GetBindable<bool>(AWBWSetting.ReplayShowReinforcementReach).Value = false);
            AddUntilStep("Nobody owns anything", () => !ReplayController.Map.GetReinforcementReachAt(new Vector2I(0, base_row)).OwnerID.HasValue);
        }

        private ReinforcementReachTile tileAt(int x, int y = base_row) => ReplayController.Map.GetReinforcementReachAt(new Vector2I(x, y));

        private long? ownerAt(int x) => tileAt(x).OwnerID;

        private float arrivalAt(int x, int y = base_row) => tileAt(x, y).Arrival;

        private float marginAt(int x) => tileAt(x).Margin;

        private float neutralAt(int x) => tileAt(x).NeutralDistance;

        private static bool approximately(float actual, float expected) => System.Math.Abs(actual - expected) < 0.001f;

        /// <param name="wallColumn">
        /// Column to fill top to bottom with intact pipe seams, cutting the map in two, or -1 for no
        /// wall. Building ids start well above the bases' so the two cannot collide.
        /// </param>
        /// <param name="seaWidth">
        /// How many columns of sea to lay down from <paramref name="seaColumn"/>. More than one puts a
        /// tile of water out of reach of either bank, which is where a ferry has to come and fetch.
        /// </param>
        /// <param name="secondBase">
        /// Whether player 1 gets a base. The transport tests leave it out: with a base on the far bank
        /// that player owns it whatever player 0 does, so a ferry arriving there would change nothing
        /// anyone can see. Without it, the far bank belongs to nobody until the ferry reaches it.
        /// </param>
        private void loadTwoBaseMap(int wallColumn = -1, int seaColumn = -1, int seaWidth = 1, Vector2I? landerAt = null, Vector2I? blackBoatAt = null, bool secondBase = true)
        {
            var replayData = CreateBasicReplayData(2);
            var turn = CreateBasicTurnData(replayData);

            addBuilding(turn, 0, new Vector2I(0, base_row), orange_star_base);

            if (secondBase)
                addBuilding(turn, 1, new Vector2I(map_width - 1, base_row), blue_moon_base);

            if (wallColumn >= 0)
            {
                for (int y = 0; y < map_height; y++)
                    addBuilding(turn, 100 + y, new Vector2I(wallColumn, y), vertical_pipe_seam);
            }

            if (landerAt.HasValue)
                turn.ReplayUnit.Add(200, CreateBasicReplayUnit(200, 0, "Lander", landerAt.Value));

            if (blackBoatAt.HasValue)
                turn.ReplayUnit.Add(201, CreateBasicReplayUnit(201, 0, "Black Boat", blackBoatAt.Value));

            replayData.TurnData.Add(turn);

            var map = CreateBasicMap(map_width, map_height);

            if (seaColumn >= 0)
            {
                for (int y = 0; y < map_height; y++)
                {
                    for (int x = seaColumn; x < seaColumn + seaWidth; x++)
                        map.Ids[y * map_width + x] = sea;
                }
            }

            ReplayController.LoadReplay(replayData, map);
        }

        private static void addBuilding(TurnData turn, long id, Vector2I position, int terrainID)
        {
            turn.Buildings.Add(position, new ReplayBuilding
            {
                ID = id,
                Position = position,
                TerrainID = terrainID,
                Capture = 20
            });
        }
    }
}
