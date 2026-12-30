using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using AWBWApp.Game.API.Replay;
using AWBWApp.Game.API.Replay.Actions;
using AWBWApp.Game.Game.Building;
using AWBWApp.Game.Game.COs;
using AWBWApp.Game.Game.Country;
using AWBWApp.Game.Game.Damage;
using AWBWApp.Game.Game.Tile;
using AWBWApp.Game.Game.Units;
using AWBWApp.Game.Helpers;
using AWBWApp.Game.Input;
using AWBWApp.Game.UI;
using AWBWApp.Game.UI.Components;
using AWBWApp.Game.UI.Replay;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Development;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Logging;
using osu.Framework.Threading;
using osuTK;
using osuTK.Graphics;

namespace AWBWApp.Game.Game.Logic
{
    public partial class GameMap : Container, IKeyBindingHandler<AWBWGlobalAction>
    {
        public Vector2I MapSize { get; protected set; }

        [Resolved]
        protected TerrainTileStorage TerrainTileStorage { get; private set; }

        [Resolved]
        protected BuildingStorage BuildingStorage { get; private set; }

        [Resolved]
        protected UnitStorage UnitStorage { get; private set; }

        [Resolved]
        protected CountryStorage CountryStorage { get; private set; }

        [Resolved]
        protected COStorage COStorage { get; private set; }

        protected CustomShoalGenerator ShoalGenerator { get; set; }

        public Bindable<WeatherType> CurrentWeather = new Bindable<WeatherType>();

        protected readonly TileGridContainer<DrawableTile> TileGrid;
        protected readonly TileGridContainer<DrawableBuilding> BuildingGrid;
        protected bool HasLoadedMap;

        protected readonly Container<DrawableUnit> UnitsDrawable;
        protected Dictionary<long, DrawableUnit> Units;

        private readonly UnitRangeIndicator rangeIndicator;
        private readonly AttackCalculatorIndicator attackCalculatorIndicator;
        protected TileCursor TileCursor;

        public string TerrainName;

        private FogOfWarGenerator fogOfWarGenerator;

        private readonly ReinforcementReachDrawable reinforcementReach;
        private ReinforcementReachGenerator reinforcementReachGenerator;

        private Bindable<bool> showReinforcementReach;
        private Bindable<string> reinforcementReachUnit;
        private Bindable<bool> reinforcementReachPipeSeamsAsPlains;
        private Bindable<ReinforcementReachTransports> reinforcementReachTransports;

        /// <summary>
        /// Set whenever something the reach field is derived from moves — a building changing hands,
        /// the weather turning, a power starting or ending. The field itself is rebuilt at most once a
        /// frame in <see cref="Update"/>, because several of those can land in the same action.
        /// </summary>
        private bool reinforcementReachDirty;

        private const double reinforcement_reach_fade = 150;

        private const string pipe_seam_building_type = "PipeSeam";

        /// <summary>
        /// The last line logged about the reach field, so that a rebuild on every action does not fill
        /// the log with the same sentence.
        /// </summary>
        private string lastReinforcementReachReport;

        private readonly EffectAnimationController effectAnimationController;

        protected ReplayController ReplayController;

        private readonly MovingGrid grid;

        private bool animatingMapStart;

        private Bindable<bool> revealUnknownInformation;

        public IBindable<bool> RevealUnknownInformation => revealUnknownInformation;

        private Bindable<bool> showGridlines;
        private Bindable<bool> showTileCursor;

        protected DetailedInformationPopup InfoPopup;
        protected AttackCalculatorPopup AttackPopup;

        /// <summary>
        /// The unit the attack calculator is measuring from, latched when the modifier is first held.
        /// Stored by id so that stepping the replay out from under it cannot leave a stale drawable here.
        /// </summary>
        private long? attackCalculatorSourceID;

        /// <summary>
        /// Tiles the cursor has crossed since the gesture began, oldest first. A direct attack is
        /// measured from the last of these that sits beside the target.
        /// </summary>
        private readonly List<Vector2I> attackCalculatorTrail = new List<Vector2I>();

        private const int attack_calculator_trail_length = 32;

        private const int unit_deselect_delay = 500;
        private ScheduledDelegate unitDeselectDelegate;
        private bool hasShownMapOutdatedWarning;

        [Resolved]
        private AWBWAppUserInputManager inputManager { get; set; }

        public GameMap(ReplayController controller)
        {
            ReplayController = controller;

            AddRange(new Drawable[]
            {
                TileGrid = new TileGridContainer<DrawableTile>(DrawableTile.BASE_SIZE)
                {
                    Position = new Vector2(0, DrawableTile.BASE_SIZE.Y)
                },
                BuildingGrid = new TileGridContainer<DrawableBuilding>(DrawableTile.BASE_SIZE)
                {
                    Position = new Vector2(0, DrawableTile.BASE_SIZE.Y)
                },
                grid = new MovingGrid
                {
                    Position = new Vector2(-1, DrawableTile.BASE_SIZE.Y - 2),
                    Velocity = Vector2.Zero,
                    Spacing = new Vector2(16),
                    LineSize = new Vector2(2),
                    GridColor = new Color4(15, 15, 15, 255),
                },
                reinforcementReach = new ReinforcementReachDrawable(),
                UnitsDrawable = new Container<DrawableUnit>(),
                TileCursor = CreateTileCursor(),
                rangeIndicator = new UnitRangeIndicator(),
                attackCalculatorIndicator = new AttackCalculatorIndicator(),
                effectAnimationController = new EffectAnimationController
                {
                    Origin = Anchor.TopLeft,
                    Anchor = Anchor.TopLeft
                }
            });
        }

        private DependencyContainer dependencies;

        protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent)
        {
            dependencies = new DependencyContainer(base.CreateChildDependencies(parent));
            dependencies.CacheAs<IBindable<WeatherType>>(CurrentWeather);
            return dependencies;
        }

        public void ScheduleSetToLoading() => Schedule(setToLoading);

        [BackgroundDependencyLoader]
        private void load(AWBWConfigManager settings)
        {
            revealUnknownInformation = settings.GetBindable<bool>(AWBWSetting.ReplayOnlyShownKnownInfo);
            revealUnknownInformation.BindValueChanged(x => UpdateDiscoveredBuildings());
            showGridlines = settings.GetBindable<bool>(AWBWSetting.ReplayShowGridOverMap);
            showGridlines.BindValueChanged(x => grid.FadeTo(x.NewValue ? 1 : 0, 400, Easing.OutQuint), true);
            showTileCursor = settings.GetBindable<bool>(AWBWSetting.ShowTileCursor);

            showReinforcementReach = settings.GetBindable<bool>(AWBWSetting.ReplayShowReinforcementReach);
            reinforcementReachUnit = settings.GetBindable<string>(AWBWSetting.ReinforcementReachUnit);

            showReinforcementReach.BindValueChanged(_ =>
            {
                //A toggle is the user asking for it now, so it is not held back the way a map start is.
                fadeReinforcementReach(0);
                MarkReinforcementReachDirty();
            }, true);

            reinforcementReachUnit.BindValueChanged(_ => MarkReinforcementReachDirty());

            reinforcementReachPipeSeamsAsPlains = settings.GetBindable<bool>(AWBWSetting.ReinforcementReachPipeSeamsAsPlains);
            reinforcementReachPipeSeamsAsPlains.BindValueChanged(_ => MarkReinforcementReachDirty());

            reinforcementReachTransports = settings.GetBindable<ReinforcementReachTransports>(AWBWSetting.ReinforcementReachTransports);
            reinforcementReachTransports.BindValueChanged(_ => MarkReinforcementReachDirty());

            //Snow and rain change every movement cost on the map, so the whole field has to go.
            CurrentWeather.BindValueChanged(_ => MarkReinforcementReachDirty());

            revealUnknownInformation.BindValueChanged(_ => MarkReinforcementReachDirty());

            ShoalGenerator = new CustomShoalGenerator(TerrainTileStorage, BuildingStorage);
        }

        private void setToLoading()
        {
            //Todo: Fix this hardcoded map
            var loadingMap = new ReplayMap
            {
                Size = new Vector2I(33, 11),
                TerrainName = "Loading",
                Ids = new short[]
                {
                    28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28,
                    28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28,
                    28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28,
                    28, 28, 28, 01, 28, 28, 28, 01, 01, 01, 28, 28, 01, 28, 28, 01, 01, 28, 28, 01, 01, 01, 28, 01, 01, 01, 28, 01, 01, 01, 28, 28, 28,
                    28, 28, 28, 01, 28, 28, 28, 01, 28, 01, 28, 01, 28, 01, 28, 01, 28, 01, 28, 28, 01, 28, 28, 01, 28, 01, 28, 01, 28, 28, 28, 28, 28,
                    28, 28, 28, 01, 28, 28, 28, 01, 28, 01, 28, 01, 01, 01, 28, 01, 28, 01, 28, 28, 01, 28, 28, 01, 28, 01, 28, 01, 28, 01, 28, 28, 28,
                    28, 28, 28, 01, 28, 28, 28, 01, 28, 01, 28, 01, 28, 01, 28, 01, 28, 01, 28, 28, 01, 28, 28, 01, 28, 01, 28, 01, 28, 01, 28, 28, 28,
                    28, 28, 28, 01, 01, 01, 28, 01, 01, 01, 28, 01, 28, 01, 28, 01, 01, 28, 28, 01, 01, 01, 28, 01, 28, 01, 28, 01, 01, 01, 28, 28, 28,
                    28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28,
                    28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28,
                    28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28,
                }
            };

            loadingMap = ShoalGenerator.CreateCustomShoalVersion(loadingMap);

            MapSize = loadingMap.Size;
            TerrainName = "";

            //The loading map is a different size to whatever was here, and the overlay's drawables are
            //still sized for the old one. Dropping the generator parks it until SetToInitialGameState
            //builds both again together.
            reinforcementReachGenerator = null;

            TileGrid.ClearToSize(MapSize);
            BuildingGrid.ClearToSize(MapSize);
            UnitsDrawable.Clear();

            Units = new Dictionary<long, DrawableUnit>();

            var mapIdx = 0;

            for (int y = 0; y < MapSize.Y; y++)
            {
                for (int x = 0; x < MapSize.X; x++)
                {
                    var terrainId = loadingMap.Ids[mapIdx++];

                    var terrainTile = TerrainTileStorage.GetTileByAWBWId(terrainId);
                    var tile = new DrawableTile(terrainTile);
                    TileGrid.AddTile(tile, new Vector2I(x, y));
                }
            }

            AutoSizeAxes = Axes.Both;
            SetDrawableSize(new Vector2(MapSize.X * DrawableTile.BASE_SIZE.X, (MapSize.Y + 1) * DrawableTile.BASE_SIZE.Y));

            TileGrid.FadeOut().FadeIn(250);
            animateStart(4);
        }

        protected void SetDrawableSize(Vector2 size)
        {
            grid.Size = size;
            TileGrid.Size = size;
            BuildingGrid.Size = size;
            UnitsDrawable.Size = size;
            effectAnimationController.Size = size;

            //The attack calculator's gesture draws at map coordinates inside a layer of its own,
            //and that layer has to be told how big the map is like every other one here. Left at
            //nothing it is a point in the map's top left corner, and a layer is only considered
            //for drawing where its own bounds are: zoom in far enough for that corner to leave
            //the screen and the whole gesture stops being drawn, while every sibling carries on.
            attackCalculatorIndicator.Size = size;
        }

        public void SetInfoPopup(DetailedInformationPopup popup)
        {
            InfoPopup = popup;

            //Null outside a replay, where there are no exact hit points to read out of.
            popup.ReplayController = ReplayController;
        }

        /// <summary>
        /// Hands the map the tooltip to drive while the attack calculator gesture is held. Left unset
        /// outside a replay, which is what keeps the gesture out of those cases entirely.
        /// </summary>
        public void SetAttackCalculatorPopup(AttackCalculatorPopup popup)
        {
            AttackPopup = popup;
        }

        public void SetToInitialGameState(ReplayData gameState, ReplayMap map)
        {
            Assert.IsTrue(ThreadSafety.IsUpdateThread, "SetToInitialGameState was called off update thread.");
            HasLoadedMap = false;

            map = ShoalGenerator.CreateCustomShoalVersion(map);

            MapSize = map.Size;
            TerrainName = map.TerrainName;

            //Calculate the map size as this isn't given by the api
            //Todo: Check buildings
            if (AutoSizeAxes == Axes.None)
                Size = Vec2IHelper.ScalarMultiply(MapSize + new Vector2I(0, 1), DrawableTile.BASE_SIZE);

            TileGrid.ClearToSize(MapSize);
            BuildingGrid.ClearToSize(MapSize);
            UnitsDrawable.Clear();

            Units = new Dictionary<long, DrawableUnit>();

            var replayBuildings = gameState.TurnData[0].Buildings;

            for (int y = 0; y < MapSize.Y; y++)
            {
                for (int x = 0; x < MapSize.X; x++)
                {
                    var terrainId = map.Ids[y * MapSize.X + x];

                    TerrainTile terrainTile;

                    if (BuildingStorage.ContainsBuildingWithAWBWId(terrainId))
                    {
                        terrainTile = TerrainTileStorage.GetTileByCode("Plain");

                        if (!replayBuildings.TryGetValue(new Vector2I(x, y), out _))
                        {
                            if (!hasShownMapOutdatedWarning)
                            {
                                ReplayController.ShowError(new Exception("Buildings do not match replay due to a map update. This can cause further errors, proceed with caution."), false);
                                hasShownMapOutdatedWarning = true;
                            }
                        }
                    }
                    else
                        terrainTile = TerrainTileStorage.GetTileByAWBWId(terrainId);
                    var tile = new DrawableTile(terrainTile);
                    TileGrid.AddTile(tile, new Vector2I(x, y));
                }
            }

            foreach (var awbwBuilding in replayBuildings)
            {
                if (!awbwBuilding.Value.TerrainID.HasValue)
                    throw new Exception("Invalid building encountered: Missing terrain id.");

                if (!BuildingStorage.TryGetBuildingByAWBWId(awbwBuilding.Value.TerrainID.Value, out var building))
                {
                    //This is probably a terrain tile that get building properties. This can happen with pipes.
                    if (TerrainTileStorage.TryGetTileByAWBWId(awbwBuilding.Value.TerrainID.Value, out _))
                        continue;

                    Logger.Log($"Failed to find building: {awbwBuilding.Value.TerrainID.Value}");
                    building = BuildingStorage.SafeGetBuildingByAWBWId(awbwBuilding.Value.TerrainID.Value);
                }

                var position = awbwBuilding.Value.Position;

                var playerID = getPlayerIDFromCountryID(building.CountryID);
                var country = playerID.HasValue ? ReplayController.Players[playerID.Value].Country : null;
                var drawableBuilding = new DrawableBuilding(building, position, playerID, country);

                foreach (var player in gameState.ReplayInfo.Players)
                {
                    if (drawableBuilding.TeamToTile.ContainsKey(player.Value.TeamName))
                        continue;

                    drawableBuilding.TeamToTile[player.Value.TeamName] = drawableBuilding.BuildingTile;
                }

                //For testing purposes. Likely not used in any game.
                if (awbwBuilding.Value.Capture.HasValue && awbwBuilding.Value.Capture != 0)
                    drawableBuilding.CaptureHealth.Value = awbwBuilding.Value.Capture.Value;

                BuildingGrid.AddTile(drawableBuilding, position);
            }

            var replayUnits = gameState.TurnData[0].ReplayUnit;

            if (replayUnits != null)
            {
                foreach (var unit in replayUnits)
                {
                    var drawableUnit = AddUnit(unit.Value, false);

                    //For testing purposes. Likely not used in any game.
                    if (!drawableUnit.BeingCarried.Value && TryGetDrawableBuilding(drawableUnit.MapPosition, out var awbwBuilding))
                        drawableUnit.IsCapturing.Value = awbwBuilding.CaptureHealth.Value != 20 && awbwBuilding.CaptureHealth.Value != 0;
                }
            }

            fogOfWarGenerator = new FogOfWarGenerator(this);
            fogOfWarGenerator.FogOfWar.BindValueChanged(x => updateFog(x.NewValue));

            reinforcementReachGenerator = new ReinforcementReachGenerator(this);
            reinforcementReach.NewStart(this, reinforcementReachGenerator, getPlayerColours());
            MarkReinforcementReachDirty();

            //PlayerInfo is rebuilt on every load, so these bindings die with the players they are on.
            foreach (var player in ReplayController.Players)
                player.Value.Country.BindValueChanged(_ => refreshReinforcementReachColours());

            AutoSizeAxes = Axes.Both;
            SetDrawableSize(new Vector2(MapSize.X * DrawableTile.BASE_SIZE.X, (MapSize.Y + 1) * DrawableTile.BASE_SIZE.Y));

            CurrentWeather.Value = gameState.TurnData[0].StartWeather.Type;
            TileGrid.FadeIn();
            HasLoadedMap = true;
            animateStart(1.5f);
        }

        private void animateStart(float speed)
        {
            animatingMapStart = true;

            var inverseSpeed = 1 / speed;

            var offsetPosition = new Vector2(DrawableTile.HALF_BASE_SIZE.X, -3 * DrawableTile.BASE_SIZE.Y);

            for (int x = 0; x < MapSize.X; x++)
            {
                for (int y = 0; y < MapSize.Y; y++)
                {
                    var tile = TileGrid[x, y];
                    var tilePos = tile.Position;

                    tile.FadeOut().Delay((x + y) * 40 * inverseSpeed).FadeIn().MoveToOffset(offsetPosition).MoveTo(tilePos, 275 * inverseSpeed, Easing.OutCubic);

                    var coord = new Vector2I(x, y);

                    if (BuildingGrid.TryGet(coord, out var building))
                    {
                        building.FadeOut().Delay(((x + y) * 40 + 25) * inverseSpeed).FadeIn().MoveToOffset(offsetPosition)
                                .MoveTo(building.Position, 275 * inverseSpeed, Easing.OutCubic);
                    }

                    if (TryGetDrawableUnit(coord, out var unit))
                    {
                        unit.UnitAnimatingIn = true;
                        unit.FadeOut().Delay(((x + y) * 40 + 50) * inverseSpeed).FadeInFromZero().MoveToOffset(offsetPosition)
                            .MoveTo(unit.Position, 275 * inverseSpeed, Easing.OutCubic).OnComplete(x => x.UnitAnimatingIn = false);
                    }
                }
            }

            //The furthest corner starts last, and units are the last thing to start on any tile. Waiting
            //out that one covers everything, whether or not the map actually has a unit in the corner.
            var slowestStart = (MapSize.X + MapSize.Y - 2) * 40 + 50;
            fadeReinforcementReach((slowestStart + 275) * inverseSpeed);
        }

        protected override void Update()
        {
            base.Update();

            if (!HasLoadedMap)
                return;

            if (reinforcementReachDirty)
                rebuildReinforcementReach();

            var cursor = inputManager.CurrentState.Mouse.Position;
            UpdateTileCursor(cursor);
            updateAttackCalculator(cursor);
        }

        private void updateAttackCalculator(Vector2 mousePosition)
        {
            //Without a popup there is no gesture at all.
            if (AttackPopup == null)
                return;

            if (!inputManager.CurrentState.Keyboard.ControlPressed || !IsHovered)
            {
                clearAttackCalculator();
                return;
            }

            if (!GetUnitAndTileFromMousePosition(ToLocalSpace(mousePosition), out var tilePosition, out _, out _, out var hoveredUnit))
            {
                //Off the board entirely. Keep whichever unit is latched, but stop drawing at nothing.
                attackCalculatorIndicator.HideAttack();
                AttackPopup.HideAttack();
                return;
            }

            recordAttackCalculatorTrail(tilePosition);

            //Latch onto the first unit hovered while the modifier is down, so that the cursor can
            //then wander off it without losing the attacker.
            if (attackCalculatorSourceID == null && hoveredUnit != null)
                attackCalculatorSourceID = hoveredUnit.UnitID;

            if (attackCalculatorSourceID == null)
                return;

            //The replay can be stepped while the modifier is held, which may destroy the attacker.
            if (!TryGetDrawableUnit(attackCalculatorSourceID.Value, out var source))
            {
                clearAttackCalculator();
                return;
            }

            var target = hoveredUnit != null && hoveredUnit != source ? hoveredUnit : null;

            //A direct unit has to walk up to whatever it is attacking, and the tile it stops on is
            //the ground that defends it when the counterattack lands. An indirect fires from where
            //it stands, so for one of those the line has nowhere to bend.
            var attackFrom = source.MapPosition;

            if (target != null && !DamageCalculator.IsIndirect(source.UnitData))
                attackFrom = AttackApproach.ChooseAttackFrom(source.MapPosition, target.MapPosition, MapSize, attackCalculatorTrail);

            attackCalculatorIndicator.ShowAttack(source.MapPosition, attackFrom, tilePosition, target != null);

            if (target != null)
                AttackPopup.ShowAttack(ReplayController, source, target, attackFrom, mousePosition);
            else
                AttackPopup.HideAttack();
        }

        private void recordAttackCalculatorTrail(Vector2I tilePosition)
        {
            if (attackCalculatorTrail.Count > 0 && attackCalculatorTrail[^1] == tilePosition)
                return;

            attackCalculatorTrail.Add(tilePosition);

            //Only the tail of this is ever read. Letting it grow for as long as the key is held
            //would keep a tile the cursor crossed minutes ago in play.
            if (attackCalculatorTrail.Count > attack_calculator_trail_length)
                attackCalculatorTrail.RemoveAt(0);
        }

        private void clearAttackCalculator()
        {
            attackCalculatorTrail.Clear();

            if (attackCalculatorSourceID == null)
                return;

            attackCalculatorSourceID = null;
            attackCalculatorIndicator.HideAttack();
            AttackPopup.HideAttack();
        }

        protected virtual void UpdateTileCursor(Vector2 mousePosition)
        {
            if (GetUnitAndTileFromMousePosition(ToLocalSpace(mousePosition), out var tilePosition, out var tile, out var building, out var unit) && IsHovered)
            {
                InfoPopup.ShowDetails(tile, building, unit);

                TileCursor.TilePosition = tilePosition;
                if (showTileCursor.Value)
                    TileCursor.Show();
                else
                    TileCursor.Hide();
            }
            else
            {
                InfoPopup.ShowDetails(null, null, null);
                TileCursor.Hide();
            }

            if (unit != selectedUnit)
            {
                if (unitDeselectDelegate == null)
                    unitDeselectDelegate = Scheduler.AddDelayed(() => SetUnitAsSelected(null), unit_deselect_delay);
            }
            else if (unitDeselectDelegate != null)
            {
                unitDeselectDelegate.Cancel();
                unitDeselectDelegate = null;
            }
        }

        private void updateFog(FogOfWarState[,] fogOfWar)
        {
            for (int x = 0; x < MapSize.X; x++)
            {
                for (int y = 0; y < MapSize.Y; y++)
                {
                    var fogState = fogOfWar[x, y];
                    TileGrid[x, y].FogOfWarActive.Value = fogState != FogOfWarState.AllVisible;

                    var coord = new Vector2I(x, y);
                    if (BuildingGrid.TryGet(coord, out var building))
                        building.FogOfWarActive.Value = fogState != FogOfWarState.AllVisible;

                    //Replays without pipe attack actions can occasionally lead to having 2 units on the same tile.
                    foreach (var unit in GetAllDrawableUnitsOnTile(coord))
                        unit.FogOfWarActive.Value = unit.UnitData.MovementType == MovementType.Air ? fogState == FogOfWarState.Hidden : fogState != FogOfWarState.AllVisible;
                }
            }
        }

        public static Vector2 GetDrawablePositionForTopOfTile(Vector2I tilePos) => new Vector2(tilePos.X * DrawableTile.BASE_SIZE.X, tilePos.Y * DrawableTile.BASE_SIZE.Y - 1);
        public static Vector2 GetDrawablePositionForBottomOfTile(Vector2I tilePos) => new Vector2(tilePos.X * DrawableTile.BASE_SIZE.X, (tilePos.Y + 1) * DrawableTile.BASE_SIZE.Y - 1);

        public void ScheduleUpdateToGameState(TurnData gameState, Action postUpdateAction)
        {
            if (animatingMapStart)
            {
                FinishTransforms(true);
                animatingMapStart = false;
            }

            Schedule(() =>
            {
                updateToGameState(gameState);
                postUpdateAction?.Invoke();
            });
        }

        private void updateToGameState(TurnData gameState)
        {
            //Do units first, then buildings as buildings need to set capture status on units.

            foreach (var unit in gameState.ReplayUnit)
            {
                if (Units.TryGetValue(unit.Value.ID, out DrawableUnit existingUnit))
                {
                    existingUnit.UpdateUnit(unit.Value, false);
                }
                else
                {
                    var unitData = UnitStorage.GetUnitByCode(unit.Value.UnitName);

                    var player = ReplayController.Players[unit.Value.PlayerID!.Value];
                    var drawableUnit = new DrawableUnit(unitData, unit.Value, player.Country, player.UnitFaceDirection);
                    drawableUnit.FogOfWarActive.Value = IsTileFoggy(drawableUnit.MapPosition, drawableUnit.UnitData.MovementType == MovementType.Air);
                    Units.Add(unit.Value.ID, drawableUnit);
                    UnitsDrawable.Add(drawableUnit);
                }
            }

            foreach (var unit in Units.Where(x => !gameState.ReplayUnit.ContainsKey(x.Value.UnitID)))
            {
                Units.Remove(unit.Key);
                UnitsDrawable.Remove(unit.Value, true);
            }

            for (int x = 0; x < MapSize.X; x++)
            {
                for (int y = 0; y < MapSize.Y; y++)
                {
                    var position = new Vector2I(x, y);

                    if (gameState.Buildings.TryGetValue(position, out var building))
                    {
                        UpdateBuilding(building, true);
                    }
                    else
                        BuildingGrid.RemoveTile(new Vector2I(x, y));
                }
            }

            CurrentWeather.Value = gameState.StartWeather.Type;
        }

        public void ClearFog(bool makeFoggy, bool triggerChange) => fogOfWarGenerator?.ClearFog(makeFoggy, triggerChange);
        public void UpdateFogOfWar(long playerId, int rangeIncrease, bool canSeeIntoHiddenTiles, bool resetFog = true) => fogOfWarGenerator.GenerateFogForPlayer(playerId, rangeIncrease, canSeeIntoHiddenTiles, resetFog);

        public bool IsTileFoggy(Vector2I position, bool forAirUnit)
        {
            if (fogOfWarGenerator.FogOfWar.Value == null)
                return false;

            var fogState = fogOfWarGenerator.FogOfWar.Value[position.X, position.Y];

            return forAirUnit ? (fogState == FogOfWarState.Hidden) : (fogState != FogOfWarState.AllVisible);
        }

        public DrawableUnit AddUnit(ReplayUnit unit, bool schedule = true)
        {
            var unitData = UnitStorage.GetUnitByCode(unit.UnitName);
            var player = ReplayController.Players[unit.PlayerID!.Value];
            var drawableUnit = new DrawableUnit(unitData, unit, player.Country, player.UnitFaceDirection);
            Units.Add(unit.ID, drawableUnit);

            if (schedule)
                Schedule(() => UnitsDrawable.Add(drawableUnit));
            else
                UnitsDrawable.Add(drawableUnit);

            ReplayController.Players[unit.PlayerID!.Value].UnitCount.Value++;
            return drawableUnit;
        }

        public bool TryGetDrawableUnit(long unitId, out DrawableUnit drawableUnit) => Units.TryGetValue(unitId, out drawableUnit);

        public DrawableUnit GetDrawableUnit(long unitId) => Units[unitId];

        public bool TryGetDrawableBuilding(Vector2I position, out DrawableBuilding drawableBuilding) => BuildingGrid.TryGet(position, out drawableBuilding);

        public DrawableUnit DeleteUnit(long unitId, bool explode)
        {
            if (!Units.Remove(unitId, out DrawableUnit unit))
                return null;

            if (explode && !ReplayController.ShouldPlayerActionBeHidden(unit.MapPosition, unit.UnitData.MovementType == MovementType.Air))
                playExplosion(unit.UnitData.MovementType, unit.MapPosition);

            UnitsDrawable.Remove(unit, true);
            if (unit.OwnerID.HasValue)
                ReplayController.Players[unit.OwnerID.Value].UnitCount.Value--;

            if (unit.Cargo != null)
            {
                foreach (var cargoId in unit.Cargo)
                {
                    if (cargoId == -1)
                        continue;

                    DeleteUnit(cargoId, false);
                }
            }

            return unit;
        }

        private void playExplosion(MovementType type, Vector2I unitPosition)
        {
            switch (type)
            {
                case MovementType.Air:
                    PlayEffect("Effects/Explosion/Explosion-Air", 450, unitPosition);
                    break;

                case MovementType.Sea:
                case MovementType.Lander:
                    PlayEffect("Effects/Explosion/Explosion-Sea", 350, unitPosition);
                    break;

                default:
                    PlayEffect("Effects/Explosion/Explosion-Land", 500, unitPosition);
                    break;
            }
        }

        public List<DrawableUnit> GetUnitsWithDistance(Vector2I position, int distance)
        {
            var unitsWithRange = new List<DrawableUnit>();

            foreach (var unit in Units)
            {
                if ((unit.Value.MapPosition - position).ManhattonDistance() > distance)
                    continue;

                unitsWithRange.Add(unit.Value);
            }
            return unitsWithRange;
        }

        public EffectAnimation PlayEffect(string animation, double duration, Vector2I mapPosition, double startDelay = 0, Action<EffectAnimation> onLoaded = null) => effectAnimationController.PlayAnimation(animation, duration, mapPosition, startDelay, onLoaded);

        public EffectAnimation PlaySelectionAnimation(DrawableUnit unit)
        {
            var effect = PlayEffect("Effects/Select", 100, unit.MapPosition, 0,
                x => x.FadeTo(0.5f).ScaleTo(0.5f)
                      .FadeTo(1, 150, Easing.In).ScaleTo(1, 300, Easing.OutBounce).Then().Expire());
            return effect;
        }

        public EffectAnimation PlaySelectionAnimation(DrawableBuilding building)
        {
            var effect = PlayEffect("Effects/Select", 100, building.MapPosition, 0,
                x => x.FadeTo(0.5f).ScaleTo(0.5f)
                      .FadeTo(1, 150, Easing.In).ScaleTo(1, 300, Easing.OutBounce).Then().Expire());
            return effect;
        }

        public void ClearAllEffects()
        {
            effectAnimationController.Clear();
        }

        public DrawableUnit GetDrawableUnit(Vector2I unitPosition)
        {
            //Todo: query by position rather than iterate over everything
            foreach (var unit in Units)
            {
                if (unit.Value.MapPosition == unitPosition && !unit.Value.BeingCarried.Value)
                    return unit.Value;
            }

            throw new Exception("Unable to find unit at position: " + unitPosition);
        }

        public bool TryGetDrawableUnit(Vector2I unitPosition, out DrawableUnit unit)
        {
            //Todo: query by position rather than iterate over everything
            foreach (var checkUnit in Units)
            {
                if (checkUnit.Value.MapPosition == unitPosition && !checkUnit.Value.BeingCarried.Value)
                {
                    unit = checkUnit.Value;
                    return true;
                }
            }

            unit = null;
            return false;
        }

        public IEnumerable<DrawableUnit> GetAllDrawableUnitsOnTile(Vector2I unitPosition)
        {
            foreach (var checkUnit in Units)
            {
                if (checkUnit.Value.MapPosition == unitPosition && !checkUnit.Value.BeingCarried.Value)
                    yield return checkUnit.Value;
            }
        }

        public IEnumerable<DrawableUnit> GetDrawableUnitsFromPlayer(long playerId)
        {
            return Units.Values.Where(x => x.OwnerID.HasValue && x.OwnerID == playerId);
        }

        public IEnumerable<DrawableBuilding> GetDrawableBuildingsForPlayer(long playerId)
        {
            foreach (var building in BuildingGrid)
            {
                if (building.OwnerID.HasValue && building.OwnerID == playerId)
                    yield return building;
            }
        }

        public DrawableTile GetDrawableTile(Vector2I position) => TileGrid[position.X, position.Y];


        /// <summary>
        /// The defence stars a unit standing here would get. A building covers the tile beneath it.
        /// </summary>
        public int GetTerrainDefenceAt(Vector2I position)
        {
            if (BuildingGrid.TryGet(position, out var building))
                return building.BuildingTile.BaseDefence;

            return TileGrid[position.X, position.Y].TerrainTile.BaseDefence;
        }

        /// <summary>
        /// What the damage charts call the terrain here, for the four COs that get a bonus from it.
        /// </summary>
        public string GetDamageTerrainAt(Vector2I position)
        {
            BuildingGrid.TryGet(position, out var building);
            return DamageTerrain.For(TileGrid[position.X, position.Y].TerrainTile, building?.BuildingTile);
        }

        /// <summary>
        /// How many buildings of one type a player holds, by <see cref="BuildingTile.BuildingType"/>
        /// - "ComTower" and "City" being the two the damage calculator asks about.
        /// </summary>
        /// <remarks>
        /// Counted by sweeping the board rather than kept as a running total, since nothing else
        /// needs the number and the only caller asks while a tooltip is open.
        /// </remarks>
        public int CountBuildingsForPlayer(string buildingType, long playerID)
        {
            var count = 0;

            foreach (var building in BuildingGrid)
            {
                if (building.OwnerID == playerID && building.BuildingTile.BuildingType == buildingType)
                    count++;
            }

            return count;
        }

        public void UpdateBuilding(ReplayBuilding awbwBuilding, bool setBuildingToReady)
        {
            //Captures, destroyed pipe seams and fired silos all funnel through here, and each of them can
            //move the reach field. The DrawableBuilding is replaced rather than mutated on a change of
            //hands, so there is no ownership bindable to listen to instead.
            MarkReinforcementReachDirty();

            var tilePosition = awbwBuilding.Position;

            if (!BuildingGrid.TryGet(tilePosition, out DrawableBuilding building))
            {
                if (!awbwBuilding.TerrainID.HasValue)
                    throw new Exception("Tried to update a missing building. But it didn't have a terrain id.");

                void update(BuildingTile tile, bool safe)
                {
                    var playerID = getPlayerIDFromCountryID(safe ? 23 : tile.CountryID);
                    var country = playerID.HasValue ? ReplayController.Players[playerID.Value].Country : null;
                    var drawableBuilding = new DrawableBuilding(tile, tilePosition, playerID, country);
                    if (awbwBuilding.Capture.HasValue)
                        drawableBuilding.CaptureHealth.Value = awbwBuilding.Capture.Value;
                    drawableBuilding.FogOfWarActive.Value = IsTileFoggy(awbwBuilding.Position, false);
                    BuildingGrid.AddTile(drawableBuilding, tilePosition);
                }

                if (BuildingStorage.TryGetBuildingByAWBWId(awbwBuilding.TerrainID.Value, out var buildingTile))
                {
                    update(buildingTile, false);
                    return;
                }

                if (TerrainTileStorage.TryGetTileByAWBWId(awbwBuilding.TerrainID.Value, out _))
                    return;

                Logger.Log($"Failed to find building: {awbwBuilding.TerrainID.Value}");
                buildingTile = BuildingStorage.SafeGetBuildingByAWBWId(awbwBuilding.TerrainID.Value);
                update(buildingTile, true);
                return;
            }

            var comparisonTerrainId = awbwBuilding.TerrainID ?? 0;

            //Safety for new buildings.
            if (comparisonTerrainId > BuildingStorage.HighestBuildingId)
            {
                var buildId = (comparisonTerrainId - (BuildingStorage.HighestBuildingId + 1)) % 7;
                comparisonTerrainId = buildId + (BuildingStorage.HighestBuildingId - 6);
            }

            if (comparisonTerrainId != 0 && building.BuildingTile.AWBWID != comparisonTerrainId)
            {
                BuildingGrid.RemoveTile(tilePosition);

                if (awbwBuilding.TerrainID.HasValue && awbwBuilding.TerrainID != 0)
                {
                    if (BuildingStorage.TryGetBuildingByAWBWId(awbwBuilding.TerrainID.Value, out var buildingTile))
                    {
                        var playerID = getPlayerIDFromCountryID(buildingTile.CountryID);
                        var country = playerID.HasValue ? ReplayController.Players[playerID.Value].Country : null;
                        var newBuilding = new DrawableBuilding(buildingTile, tilePosition, playerID, country);
                        transferDiscovery(building, newBuilding);
                        newBuilding.FogOfWarActive.Value = IsTileFoggy(awbwBuilding.Position, false);
                        BuildingGrid.AddTile(newBuilding, tilePosition);
                        building = newBuilding;
                    }
                    else if (TerrainTileStorage.TryGetTileByAWBWId(awbwBuilding.TerrainID.Value, out var terrainTile))
                    {
                        //Likely a blown up pipe. May need to change the tile underneath

                        var tile = TileGrid[tilePosition.X, tilePosition.Y];

                        if (tile.TerrainTile != terrainTile)
                        {
                            var newTile = new DrawableTile(terrainTile);

                            TileGrid.AddTile(newTile, tilePosition);
                            newTile.FogOfWarActive.Value = IsTileFoggy(tilePosition, false);
                        }
                    }
                }
            }

            //Todo: Is this always the case
            if (setBuildingToReady)
                building.HasDoneAction.Value = false;
            building.CaptureHealth.Value = awbwBuilding.Capture ?? 20;

            if (TryGetDrawableUnit(awbwBuilding.Position, out var unit))
                unit.IsCapturing.Value = awbwBuilding.Capture != awbwBuilding.LastCapture && awbwBuilding.Capture != 20 && awbwBuilding.Capture != 0;
        }

        public void RegisterDiscovery(DiscoveryCollection collection)
        {
            var team = GetCurrentTeamVisibility();

            foreach (var id in collection.DiscoveryByID)
            {
                foreach (var discovered in id.Value.DiscoveredBuildings)
                {
                    if (!TryGetDrawableBuilding(discovered.Key, out var discBuilding))
                        continue;

                    if (BuildingStorage.TryGetBuildingByAWBWId(discovered.Value.TerrainID!.Value, out var building))
                    {
                        discBuilding.TeamToTile[id.Key] = building;
                        discBuilding.UpdateFogOfWarBuilding(revealUnknownInformation.Value, team);
                    }
                    else
                    {
                        if (discovered.Value.TerrainID!.Value != 115 && discovered.Value.TerrainID!.Value != 116)
                            throw new Exception("A building was turned into a terrain tile, and it was not a pipe?");

                        //If a building is changed from a Pipe to a Pipe Seam, this will trigger.
                        //These actions are seen by everyone, even through fog.
                        //Todo: Does this cause other issues?

                        UpdateBuilding(discovered.Value, false);
                    }
                }
            }
        }

        public void UndoDiscovery(DiscoveryCollection collection)
        {
            var team = GetCurrentTeamVisibility();

            foreach (var building in collection.OriginalDiscovery)
            {
                if (!TryGetDrawableBuilding(building.Key, out var discBuilding))
                    continue;

                discBuilding.TeamToTile.SetTo(building.Value);
                discBuilding.UpdateFogOfWarBuilding(revealUnknownInformation.Value, team);
            }
        }

        public void UpdateDiscoveredBuildings()
        {
            var team = GetCurrentTeamVisibility();
            foreach (var building in BuildingGrid)
                building.UpdateFogOfWarBuilding(revealUnknownInformation.Value, team);
        }

        private void transferDiscovery(DrawableBuilding originalBuilding, DrawableBuilding newBuilding)
        {
            newBuilding.TeamToTile.SetTo(originalBuilding.TeamToTile);

            if (originalBuilding.OwnerID.HasValue)
                newBuilding.TeamToTile[ReplayController.Players[originalBuilding.OwnerID.Value].Team] = newBuilding.BuildingTile;
            if (newBuilding.OwnerID.HasValue)
                newBuilding.TeamToTile[ReplayController.Players[newBuilding.OwnerID.Value].Team] = newBuilding.BuildingTile;
            newBuilding.UpdateFogOfWarBuilding(revealUnknownInformation.Value, GetCurrentTeamVisibility());
        }

        protected virtual string GetCurrentTeamVisibility()
        {
            if (ReplayController.CurrentFogView.Value is long id)
                return ReplayController.Players[id].Team;

            var team = ReplayController.CurrentFogView.Value as string;
            return team.IsNullOrEmpty() ? ReplayController.ActivePlayer.Team : team;
        }

        public virtual bool OnPressed(KeyBindingPressEvent<AWBWGlobalAction> e)
        {
            if (e.Repeat)
                return false;

            switch (e.Action)
            {
                case AWBWGlobalAction.ShowUnitsAndBuildingsInFog:
                    revealUnknownInformation.Value = !revealUnknownInformation.Value;
                    return true;

                case AWBWGlobalAction.ShowGridLines:
                    showGridlines.Value = !showGridlines.Value;
                    return true;

                case AWBWGlobalAction.ShowTileCursor:
                    showTileCursor.Value = !showTileCursor.Value;
                    return true;

                case AWBWGlobalAction.ShowReinforcementReach:
                    showReinforcementReach.Value = !showReinforcementReach.Value;
                    return true;
            }

            return false;
        }

        public void OnReleased(KeyBindingReleaseEvent<AWBWGlobalAction> e)
        {
        }

        private DrawableUnit selectedUnit;
        private int drawMode;

        public bool SetUnitAsSelected(DrawableUnit unit)
        {
            if (unit == null)
            {
                drawMode = 0;
                selectedUnit = null;
                rangeIndicator.FadeOut(500, Easing.OutQuint);
                return false;
            }

            if (unit.BeingCarried.Value)
                return false;
            if (!revealUnknownInformation.Value && unit.FogOfWarActive.Value)
                return false;

            if (unit != selectedUnit)
            {
                drawMode = 0;
                selectedUnit = unit;
            }
            else if (drawMode >= 2)
            {
                drawMode = 0;
                selectedUnit = null;
                rangeIndicator.FadeOut(500, Easing.OutCubic);
                return false;
            }
            else
                drawMode++;

            if (drawMode == 1 && unit.UnitData.AttackRange == Vector2I.Zero)
                drawMode++;

            var tileList = new List<Vector2I>();

            Color4 colour;
            Color4 outlineColour;

            switch (drawMode)
            {
                case 0:
                {
                    getMovementTiles(unit, tileList);
                    colour = new Color4(50, 200, 50, 100);
                    outlineColour = new Color4(100, 150, 100, 255);
                    break;
                }

                case 1:
                {
                    var range = unit.AttackRange.Value;

                    var action = ReplayController.GetActivePowerForPlayer(unit.OwnerID!.Value);
                    range.Y += action?.COPower.PowerIncreases?.FirstOrDefault(x => x.AffectedUnits.Contains("all") || x.AffectedUnits.Contains(unit.UnitData.Name))?.RangeIncrease ?? 0;

                    var dayToDay = ReplayController.Players[unit.OwnerID!.Value].ActiveCO.Value.CO.DayToDayPower;
                    range.Y += dayToDay.PowerIncreases?.FirstOrDefault(x => x.AffectedUnits.Contains("all") || x.AffectedUnits.Contains(unit.UnitData.Name))?.RangeIncrease ?? 0;

                    if (unit.UnitData.AttackRange != Vector2I.One)
                    {
                        for (int i = range.X; i <= range.Y; i++)
                        {
                            foreach (var tile in Vec2IHelper.GetAllTilesWithDistance(unit.MapPosition, i))
                            {
                                if (tile.X < 0 || tile.Y < 0 || tile.X >= MapSize.X || tile.Y >= MapSize.Y)
                                    continue;

                                tileList.Add(tile);
                            }
                        }
                    }
                    else
                        getPossibleAttackRange(unit, tileList, range);

                    colour = new Color4(200, 90, 90, 70);
                    outlineColour = new Color4(160, 82, 51, 255);
                    break;
                }

                case 2:
                {
                    var dayToDayPower = ReplayController.Players[unit.OwnerID!.Value].ActiveCO.Value.CO.DayToDayPower;
                    var action = ReplayController.GetActivePowerForPlayer(unit.OwnerID!.Value);
                    var sightRangeModifier = dayToDayPower.SightIncrease + (action?.SightRangeIncrease ?? 0);
                    sightRangeModifier += unit.UnitData.MovementType != MovementType.Air ? TileGrid[unit.MapPosition.X, unit.MapPosition.Y].TerrainTile.SightDistanceIncrease : 0;

                    if (CurrentWeather.Value == WeatherType.Rain)
                        sightRangeModifier -= 1;

                    var vision = Math.Max(1, unit.UnitData.Vision + sightRangeModifier);

                    for (int i = 0; i <= vision; i++)
                    {
                        foreach (var tile in Vec2IHelper.GetAllTilesWithDistance(unit.MapPosition, i))
                        {
                            if (tile.X < 0 || tile.Y < 0 || tile.X >= MapSize.X || tile.Y >= MapSize.Y)
                                continue;

                            var distance = TileGrid[tile.X, tile.Y].TerrainTile.LimitFogOfWarSightDistance;
                            if (distance > 0 && distance < i)
                                continue;

                            tileList.Add(tile);
                        }
                    }

                    colour = new Color4(50, 50, 200, 100);
                    outlineColour = new Color4(100, 100, 150, 255);
                    break;
                }

                default:
                    throw new ArgumentException("Out of range", nameof(drawMode));
            }

            rangeIndicator.ShowNewRange(tileList, unit.MapPosition, colour, outlineColour);

            return true;
        }

        private void getPossibleAttackRange(DrawableUnit unit, List<Vector2I> tileList, Vector2I range)
        {
            var movementList = new List<Vector2I>();

            getMovementTiles(unit, movementList);

            var tileSet = new HashSet<Vector2I>();

            foreach (var moveTile in movementList)
            {
                for (int i = range.X; i <= range.Y; i++)
                {
                    foreach (var tile in Vec2IHelper.GetAllTilesWithDistance(moveTile, i))
                    {
                        if (tile.X < 0 || tile.Y < 0 || tile.X >= MapSize.X || tile.Y >= MapSize.Y)
                            continue;

                        tileSet.Add(tile);
                    }
                }
            }

            tileList.AddRange(tileSet);
        }

        protected override bool OnClick(ClickEvent e)
        {
            if (!HasLoadedMap)
                return base.OnClick(e);

            if (GetUnitAndTileFromMousePosition(e.MousePosition, out _, out _, out _, out var unit) && unit != null)
                return SetUnitAsSelected(unit);

            return base.OnClick(e);
        }

        protected bool GetUnitAndTileFromMousePosition(Vector2 cursor, out Vector2I tilePosition, out DrawableTile tile, out DrawableBuilding building, out DrawableUnit unit)
        {
            tile = null;
            building = null;
            unit = null;
            tilePosition = Vector2I.Zero;

            if (cursor.X < 0 || cursor.X >= DrawSize.X)
                return false;
            if (cursor.Y < DrawableTile.BASE_SIZE.Y || cursor.Y >= DrawSize.Y)
                return false;

            cursor.Y -= DrawableTile.BASE_SIZE.Y;

            //Doubly make sure that we aren't trying to get a tile outside of what we have.
            tilePosition = new Vector2I((int)(cursor.X / DrawableTile.BASE_SIZE.X), (int)(cursor.Y / DrawableTile.BASE_SIZE.Y));
            if (tilePosition.X < 0 || tilePosition.X >= MapSize.X || tilePosition.Y < 0 || tilePosition.Y >= MapSize.Y)
                return false;

            TryGetDrawableUnit(tilePosition, out unit);
            BuildingGrid.TryGet(tilePosition, out building);
            tile = TileGrid[tilePosition.X, tilePosition.Y];
            Debug.Assert(tile != null);

            return true;
        }

        private void getMovementTiles(DrawableUnit unit, List<Vector2I> positions)
        {
            var visited = new HashSet<Vector2I>();
            var queue = new PriorityQueue<Vector2I, int>();

            queue.Enqueue(unit.MapPosition, 0);

            var movementRange = unit.MovementRange.Value;

            COPower dayToDay;

            if (ReplayController != null)
            {
                var action = ReplayController.GetActivePowerForPlayer(unit.OwnerID!.Value);
                dayToDay = ReplayController.Players[unit.OwnerID!.Value].ActiveCO.Value.CO.DayToDayPower;
                movementRange += action?.MovementRangeIncrease ?? 0;
            }
            else
                dayToDay = COStorage.GetCOByName("No CO").DayToDayPower; //In case this is triggered outside a replay

            void addTileToQueueIfPossible(Vector2I position, int movement)
            {
                if (visited.Contains(position))
                    return;

                if (!TryGetMoveCost(position, unit.UnitData.MovementType, dayToDay, out var cost))
                    return;

                if (movement + cost <= movementRange)
                    queue.Enqueue(position, movement + cost);
            }

            while (queue.TryDequeue(out var tilePos, out var movement))
            {
                if (visited.Contains(tilePos))
                    continue;

                visited.Add(tilePos);
                positions.Add(tilePos);

                addTileToQueueIfPossible(tilePos + new Vector2I(1, 0), movement);
                addTileToQueueIfPossible(tilePos + new Vector2I(-1, 0), movement);
                addTileToQueueIfPossible(tilePos + new Vector2I(0, 1), movement);
                addTileToQueueIfPossible(tilePos + new Vector2I(0, -1), movement);
            }
        }

        /// <summary>
        /// Flags the reinforcement reach field as out of date. Cheap, and safe to call repeatedly —
        /// the rebuild happens once in <see cref="Update"/>, not here.
        /// </summary>
        /// <remarks>
        /// There is deliberately no undo counterpart. The field is derived from the map as it stands,
        /// so stepping backwards through the replay simply rebuilds it from the restored state.
        /// </remarks>
        public void MarkReinforcementReachDirty() => reinforcementReachDirty = true;

        /// <summary>
        /// Brings the overlay to whatever <see cref="AWBWSetting.ReplayShowReinforcementReach"/> says it
        /// should be, optionally after a wait.
        /// </summary>
        /// <param name="delay">
        /// How long to hold it back first. Used at map start so the overlay does not sit at full
        /// strength over tiles that are still flying in. <see cref="ScheduleUpdateToGameState"/> finishes
        /// transforms on the whole map, so stepping the replay before the wait is up simply shows it.
        /// </param>
        private void fadeReinforcementReach(double delay)
        {
            reinforcementReach.ClearTransforms();

            if (!showReinforcementReach.Value)
            {
                reinforcementReach.FadeOut(reinforcement_reach_fade, Easing.OutQuint);
                return;
            }

            if (delay > 0)
                reinforcementReach.Alpha = 0;

            reinforcementReach.Delay(delay).FadeIn(reinforcement_reach_fade, Easing.OutQuint);
        }

        /// <summary>
        /// Repaints the overlay after someone changes a player's country in the player list. The field
        /// is keyed by player rather than by country, so only the colours move — nothing is recomputed.
        /// </summary>
        private void refreshReinforcementReachColours() => reinforcementReach.SetPlayerColours(getPlayerColours());

        /// <summary>
        /// Logs what the last rebuild did, but only when that changes. The field is rebuilt on most
        /// actions, so logging every one would bury the interesting line; logging only on a change
        /// still catches a map that comes up blank and a map that stops being blank.
        /// </summary>
        private void reportReinforcementReach(string report)
        {
            if (report == lastReinforcementReachReport)
                return;

            lastReinforcementReachReport = report;
            Logger.Log($"Reinforcement reach [{TerrainName}] {report}", level: LogLevel.Verbose);
        }

        /// <summary>
        /// Counted through the same fog gate the sources use, so it cannot report buildings the viewer
        /// is not allowed to know about.
        /// </summary>
        private int countVisibleBuildingsOfType(string buildingType)
        {
            var count = 0;

            foreach (var building in BuildingGrid)
            {
                if (GetReachBuildingTileOf(building).BuildingType == buildingType)
                    count++;
            }

            return count;
        }

        private int countBuildings()
        {
            var count = 0;

            foreach (var _ in BuildingGrid)
                count++;

            return count;
        }

        private int countOwnedReachTiles()
        {
            var field = reinforcementReachGenerator?.Reach.Value;

            if (field == null)
                return 0;

            var count = 0;

            for (int x = 0; x < field.GetLength(0); x++)
            {
                for (int y = 0; y < field.GetLength(1); y++)
                {
                    if (field[x, y].OwnerID.HasValue)
                        count++;
                }
            }

            return count;
        }

        /// <summary>
        /// This tile's reading in the reinforcement reach field. Unowned, at infinite distance, while
        /// the overlay is off or has not been built yet.
        /// </summary>
        public ReinforcementReachTile GetReinforcementReachAt(Vector2I position)
        {
            var field = reinforcementReachGenerator?.Reach.Value;

            if (field == null || position.X < 0 || position.Y < 0 || position.X >= field.GetLength(0) || position.Y >= field.GetLength(1))
            {
                //The turns are spelled out rather than left to default, because their "nobody" is
                //int.MaxValue and a struct's is 0 — which would make the two compare equal and read as
                //a dead heat. See ReinforcementReachGenerator.IsContested.
                return new ReinforcementReachTile
                {
                    Arrival = float.PositiveInfinity,
                    Margin = float.PositiveInfinity,
                    ArrivalTurn = int.MaxValue,
                    RunnerUpTurn = int.MaxValue,
                    NeutralDistance = float.PositiveInfinity
                };
            }

            return field[position.X, position.Y];
        }

        private void rebuildReinforcementReach()
        {
            reinforcementReachDirty = false;

            if (reinforcementReachGenerator == null)
                return;

            if (!showReinforcementReach.Value || ReplayController == null)
            {
                reinforcementReachGenerator.Clear();
                reportReinforcementReach(showReinforcementReach.Value ? "off: no replay controller" : "off: overlay disabled");
                return;
            }

            if (!UnitStorage.TryGetUnitByCode(reinforcementReachUnit.Value, out var unitData))
            {
                reinforcementReachGenerator.Clear();
                reportReinforcementReach($"blank: '{reinforcementReachUnit.Value}' is not a unit in Units.json");
                return;
            }

            var players = buildReinforcementReachPlayers(unitData);

            //An empty field is usually the correct answer rather than a fault — a map whose only airports
            //are still neutral genuinely has nowhere to build a copter from — so it is reported to the
            //log and drawn as nothing at all, without interrupting the user.
            if (players.Count <= 0)
            {
                var buildingType = GetProductionBuildingType(unitData.MovementType);

                reinforcementReachGenerator.Clear();
                reportReinforcementReach($"blank: no {buildingType} owned by any surviving player, for {unitData.Name}"
                                         + $" (map has {countBuildings()} buildings, {countVisibleBuildingsOfType(buildingType)} of that type,"
                                         + $" fog reveal {revealUnknownInformation.Value})");
                return;
            }

            reinforcementReachGenerator.Generate(unitData.MovementType, players, reinforcementReachPipeSeamsAsPlains.Value);

            reportReinforcementReach($"{unitData.Name}: {players.Count} players, {players.Sum(x => x.Sources.Count)} sources,"
                                     + $" {players.Sum(x => x.Transports.Count)} transports,"
                                     + $" {countOwnedReachTiles()}/{MapSize.X * MapSize.Y} tiles owned, alpha {reinforcementReach.Alpha:0.00}");
        }

        private List<ReinforcementReachPlayer> buildReinforcementReachPlayers(UnitData unitData)
        {
            var players = new List<ReinforcementReachPlayer>();

            var buildingType = GetProductionBuildingType(unitData.MovementType);
            if (buildingType == null)
                return players;

            var byPlayer = new Dictionary<long, ReinforcementReachPlayer>();

            foreach (var building in BuildingGrid)
            {
                var owner = GetReachOwnerOf(building);
                if (!owner.HasValue)
                    continue;

                //The shown tile is what decides the type too, so a base the viewer has only ever seen as
                //a neutral city does not quietly start producing tanks.
                var tile = GetReachBuildingTileOf(building);
                if (tile.BuildingType != buildingType)
                    continue;

                if (!ReplayController.Players.TryGetValue(owner.Value, out var info) || info.Eliminated.Value)
                    continue;

                if (!byPlayer.TryGetValue(owner.Value, out var player))
                {
                    var activePower = ReplayController.GetActivePowerForPlayer(owner.Value);

                    player = new ReinforcementReachPlayer
                    {
                        PlayerID = owner.Value,
                        DayToDay = info.ActiveCO.Value.CO.DayToDayPower,
                        MovementRange = unitData.MovementRange + (activePower?.MovementRangeIncrease ?? 0)
                    };

                    addReinforcementReachTransports(player, unitData, activePower?.MovementRangeIncrease ?? 0);

                    byPlayer.Add(owner.Value, player);
                    players.Add(player);
                }

                player.Sources.Add(building.MapPosition);
            }

            return players;
        }

        /// <summary>
        /// The units the reinforcement reach overlay offers to measure. Deliberately a handful rather
        /// than everything buildable: these four span the movement types that actually read differently
        /// on a map — foot over mountains, tyres down roads, treads, and air ignoring all of it.
        /// </summary>
        public static readonly string[] MEASURABLE_UNITS = { "Infantry", "Recon", "Tank", "B-Copter" };

        /// <summary>
        /// What each transport will carry, and whether it counts as naval. The player normally never
        /// needs these rules — it replays loads rather than validating them — so this is the only place
        /// in the codebase that states them, and it exists solely for the reach overlay.
        /// </summary>
        /// <remarks>
        /// Capacity is deliberately ignored. The overlay asks whether a route exists at all, and a
        /// lander being full this turn says nothing about whether the route is there.
        /// </remarks>
        private static readonly Dictionary<string, (MovementType Carries, bool Naval)> transport_rules = new Dictionary<string, (MovementType, bool)>
        {
            //Landers take anything that drives or walks; black boats only foot soldiers.
            { "Lander", (MovementType.LightInf | MovementType.HeavyInf | MovementType.Tire | MovementType.Tread, true) },
            { "Black Boat", (MovementType.LightInf | MovementType.HeavyInf, true) },
            { "Cruiser", (MovementType.Air, true) },
            { "Carrier", (MovementType.Air, true) },
            { "APC", (MovementType.LightInf | MovementType.HeavyInf, false) },
            { "T-Copter", (MovementType.LightInf | MovementType.HeavyInf, false) }
        };

        /// <summary>
        /// Collects the player's transports that are on the board right now and could carry the unit
        /// being measured.
        /// </summary>
        /// <remarks>
        /// Only what is actually standing there — a transport that could be built later is already
        /// covered by the production buildings. A transport being carried itself does not count, since
        /// it is not where it appears to be.
        /// </remarks>
        private void addReinforcementReachTransports(ReinforcementReachPlayer player, UnitData unitData, int movementRangeIncrease)
        {
            var allowed = reinforcementReachTransports.Value;

            if (allowed == ReinforcementReachTransports.None)
                return;

            foreach (var unit in GetDrawableUnitsFromPlayer(player.PlayerID))
            {
                if (unit.BeingCarried.Value)
                    continue;

                if (!revealUnknownInformation.Value && unit.FogOfWarActive.Value)
                    continue;

                if (!transport_rules.TryGetValue(unit.UnitData.Name, out var rule))
                    continue;

                if (allowed == ReinforcementReachTransports.NavalOnly && !rule.Naval)
                    continue;

                if ((rule.Carries & unitData.MovementType) == 0)
                    continue;

                player.Transports.Add(new ReinforcementReachTransport
                {
                    Position = unit.MapPosition,
                    MovementType = unit.UnitData.MovementType,
                    MovementRange = unit.UnitData.MovementRange + movementRangeIncrease
                });
            }
        }

        /// <summary>
        /// Which building produces a unit of this movement type, by <see cref="BuildingTile.BuildingType"/>.
        /// </summary>
        /// <returns><c>null</c> for movement types nothing builds — pipe runners have no source building.</returns>
        private static string GetProductionBuildingType(MovementType moveType)
        {
            switch (moveType)
            {
                case MovementType.LightInf:
                case MovementType.HeavyInf:
                case MovementType.Tire:
                case MovementType.Tread:
                    return "Base";

                case MovementType.Air:
                    return "Airport";

                case MovementType.Sea:
                case MovementType.Lander:
                    return "Port";

                default:
                    return null;
            }
        }

        /// <summary>
        /// The building as the reach field is allowed to see it. In a fogged replay with hidden
        /// information hidden, that is what the viewing team last saw rather than what is really there —
        /// otherwise the overlay would mark out every base the viewer has not scouted.
        /// </summary>
        private BuildingTile GetReachBuildingTileOf(DrawableBuilding building)
        {
            if (revealUnknownInformation.Value || !building.FogOfWarActive.Value)
                return building.BuildingTile;

            return building.ShownBuildingTile;
        }

        private long? GetReachOwnerOf(DrawableBuilding building)
        {
            if (revealUnknownInformation.Value || !building.FogOfWarActive.Value)
                return building.OwnerID;

            return getPlayerIDFromCountryID(building.ShownBuildingTile.CountryID);
        }

        /// <summary>
        /// The colours the reinforcement reach overlay draws each player's territory in.
        /// </summary>
        /// <remarks>
        /// Not the faction colours themselves. Taken at face value those are wildly uneven as a
        /// territory wash — see <see cref="ReinforcementReachPalette"/> for how far apart and why —
        /// so the overlay uses an evened out set derived from them. Everything else on screen still
        /// shows the real colour.
        /// </remarks>
        private Dictionary<long, Color4> getPlayerColours()
        {
            var colours = new Dictionary<long, Color4>();

            if (ReplayController == null)
                return colours;

            foreach (var player in ReplayController.Players)
            {
                var country = player.Value.Country.Value;
                if (country == null)
                    continue;

                colours[player.Key] = ReinforcementReachPalette.GetColour(country);
            }

            return colours;
        }

        /// <summary>
        /// The movement points <paramref name="moveType"/> spends to enter <paramref name="position"/>,
        /// with the current weather and the CO's day to day power already applied.
        /// </summary>
        /// <returns>
        /// <c>false</c> when the tile is off the map, or when this movement type cannot enter it at all —
        /// a movement type absent from a tile's <see cref="TerrainTile.MovementCostsPerType"/> is impassable.
        /// </returns>
        public bool TryGetMoveCost(Vector2I position, MovementType moveType, COPower dayToDay, out int cost, bool pipeSeamsAsPlains = false)
        {
            cost = 0;

            if (!TryGetTerrainTypeAndMovementCostsForTile(position, out var terrainType, out var moveCosts, pipeSeamsAsPlains))
                return false;

            if (!moveCosts.TryGetValue(moveType, out cost))
                return false;

            if (dayToDay.MoveCostPerTile != null && CurrentWeather.Value != WeatherType.Snow)
                cost = dayToDay.MoveCostPerTile.Value;
            else if (CurrentWeather.Value != WeatherType.Clear)
                cost = GetMovementCostForCurrentWeather(moveType, terrainType, cost, dayToDay.WeatherWithNoMovementAffect, dayToDay.WeatherWithAdditionalMovementAffect);

            return true;
        }

        protected bool TryGetTerrainTypeAndMovementCostsForTile(Vector2I position, out TerrainType terrainType, out Dictionary<MovementType, int> moveCosts, bool pipeSeamsAsPlains = false)
        {
            if (position.X < 0 || position.X >= MapSize.X || position.Y < 0 || position.Y >= MapSize.Y)
            {
                terrainType = TerrainType.None;
                moveCosts = null;
                return false;
            }

            if (TryGetDrawableBuilding(position, out var building))
            {
                //An intact seam is a wall a player can choose to knock down, so the reach overlay can be
                //asked to cost it as though they already had. Blown seams are terrain, not buildings, so
                //they never reach this branch and need no special case.
                if (pipeSeamsAsPlains && building.BuildingTile.BuildingType == pipe_seam_building_type)
                {
                    var plain = TerrainTileStorage.GetTileByCode("Plain");
                    moveCosts = plain.MovementCostsPerType;
                    terrainType = plain.TerrainType;
                    return true;
                }

                moveCosts = building.BuildingTile.MovementCostsPerType;
                terrainType = TerrainType.Building;
            }
            else
            {
                var tile = TileGrid[position.X, position.Y].TerrainTile;
                moveCosts = tile.MovementCostsPerType;
                terrainType = tile.TerrainType;
            }

            return true;
        }

        protected int GetMovementCostForCurrentWeather(MovementType moveType, TerrainType type, int cost, WeatherType noAffect = WeatherType.Clear, WeatherType additionalEffect = WeatherType.Clear)
        {
            if (CurrentWeather.Value == WeatherType.Clear || CurrentWeather.Value == noAffect)
                return cost;

            if (CurrentWeather.Value == WeatherType.Rain && additionalEffect != WeatherType.Rain)
            {
                if ((moveType & (MovementType.Tread | MovementType.Tire)) == 0)
                    return cost;

                return (type & (TerrainType.Plain | TerrainType.Forest)) != 0 ? cost + 1 : cost;
            }

            switch (moveType)
            {
                default:
                    return cost;

                case MovementType.Air:
                    return cost * 2;

                case MovementType.LightInf:
                    return (type & (TerrainType.Plain | TerrainType.Forest | TerrainType.Mountain)) != 0 ? cost * 2 : cost;

                case MovementType.HeavyInf:
                    return type == TerrainType.Mountain ? cost * 2 : cost;

                case MovementType.Lander:
                case MovementType.Sea:
                    return (type & (TerrainType.Sea | TerrainType.Building)) != 0 ? cost * 2 : cost;

                case MovementType.Tire:
                case MovementType.Tread:
                    return (type & (TerrainType.Plain | TerrainType.Forest)) != 0 ? cost + 1 : cost;
            }
        }

        private long? getPlayerIDFromCountryID(int countryID) => ReplayController.Players.FirstOrDefault(x => x.Value.OriginalCountryID == countryID).Value?.ID;

        public UnitData GetUnitDataForUnitName(string unitName) => UnitStorage.GetUnitByCode(unitName);

        public virtual TileCursor CreateTileCursor() => new TileCursor() { Alpha = 0f };
    }
}
