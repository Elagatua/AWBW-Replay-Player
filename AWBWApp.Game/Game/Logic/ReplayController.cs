using System;
using System.Collections.Generic;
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
using AWBWApp.Game.UI.Components.Tooltip;
using AWBWApp.Game.UI.Notifications;
using AWBWApp.Game.UI.Replay;
using AWBWApp.Game.UI.Weather;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Development;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Logging;
using osuTK;
using osuTK.Graphics;

namespace AWBWApp.Game.Game.Logic
{
    public partial class ReplayController : EscapeableScreen
    {
        public GameMap Map;
        public long GameID { get; private set; }

        public bool HasLoadedReplay { get; private set; }

        public StatsHandler Stats { get; private set; }

        [Resolved]
        public COStorage COStorage { get; private set; }

        [Resolved(CanBeNull = true)]
        private IO.ReplayManager replayManager { get; set; }

        [Resolved]
        private CountryStorage countryStorage { get; set; }

        [Resolved]
        private BuildingStorage buildingStorage { get; set; }

        [Resolved(CanBeNull = true)]
        private NotificationOverlay notificationOverlay { get; set; }

        [Resolved]
        private UnitStorage unitStorage { get; set; }

        [Resolved]
        private TerrainTileStorage terrainTileStorage { get; set; }

        [Resolved]
        private DamageCalculator damageCalculator { get; set; }

        private List<RegisteredPower> registeredPowers = new List<RegisteredPower>();

        private ReplayData replayData;
        private ReplayMap replayMap;

        /// <summary>
        /// What a person watching could work out about each unit's real hit points, as opposed to
        /// what the replay privately records. See <see cref="HitPointBeliefTracker"/>.
        /// </summary>
        private HitPointBeliefTracker beliefTracker;

        public BindableInt CurrentTurnIndex { get; private set; } = new BindableInt(-1);
        public int CurrentDay => currentTurn.Day;

        private IBindable<bool> showMovementArrowsBindable;

        public bool ShowMovementArrows => showMovementArrowsBindable?.Value ?? true;

        private TurnData currentTurn;
        private int currentActionIndex;

        /// <summary>
        /// The index of the last action performed in the current turn, or -1 at the turn's start.
        /// </summary>
        public int CurrentActionIndex => currentActionIndex;

        /// <summary>
        /// Per turn, the first and last action index at which each unit's hit points changed.
        /// Built during <see cref="setupActions"/> and used to work out whether a unit's exact
        /// (fractional) hit points are knowable at a given point in the replay.
        /// </summary>
        private List<Dictionary<long, (int First, int Last)>> hitPointChangesPerTurn;

        private readonly LoadingLayer loadingLayer;
        private readonly Container powerLayer;
        private readonly CameraControllerWithGrid cameraControllerWithGrid;
        private readonly ReplayBarWidget barWidget;
        private readonly ReplayPlayerList playerList;
        private readonly DetailedInformationPopup infoPopup;
        private readonly AttackCalculatorPopup attackCalculatorPopup;
        private readonly Container errorContainer;

        private IBindable<bool> skipEndTurnBindable;
        private IBindable<bool> shortenActionTooltipsBindable;
        private IBindable<bool> replayBarInPlayerList;
        private IBindable<SonjaHPVisibility> sonjaHPVisibility;

        public IBindable<bool> ShowAnimationsWhenUnitsHidden;
        public IBindable<bool> ShowClock;

        [Cached(typeof(IBindable<MapSkin>))]
        private Bindable<MapSkin> selectedMapSkin = new Bindable<MapSkin>();
        private Bindable<MapSkin> originalMapSkin;

        [Cached(typeof(IBindable<BuildingSkin>))]
        private Bindable<BuildingSkin> selectedBuildingSkin = new Bindable<BuildingSkin>();
        private Bindable<BuildingSkin> originalBuildingSkin;

        public Dictionary<long, PlayerInfo> Players { get; private set; } = new Dictionary<long, PlayerInfo>();
        public PlayerInfo ActivePlayer => currentTurn != null ? Players[currentTurn.ActivePlayerID] : null;

        public Bindable<object> CurrentFogView = new Bindable<object> { Default = "" };

        private readonly Queue<IEnumerator<ReplayWait>> currentOngoingActions = new Queue<IEnumerator<ReplayWait>>();

        private Dictionary<int, EndTurnDesync> endTurnDesyncs = new Dictionary<int, EndTurnDesync>();
        private BuildingDiscoveryController buildingDiscoveryController = new BuildingDiscoveryController();

        public const int PLAYER_LIST_WIDTH = 225;

        public BindableFloat AutoAdvanceDelay { get; private set; } = new BindableFloat(0.5f) { MaxValue = 5, MinValue = 0.05f, Precision = 0.05f };
        private AWBWGlobalAction? autoAdvance;
        private double currentAutoAdvanceDelay = -1;

        public WeatherAnimationController WeatherController;

        public ReplayController()
        {
            //Offset so the centered position would be half the bar to the right, and half a tile up. Chosen to look nice.
            var mapPadding = new MarginPadding
            {
                Top = DrawableTile.HALF_BASE_SIZE.Y,
                Bottom = 8 + DrawableTile.HALF_BASE_SIZE.Y,
                Left = DrawableTile.HALF_BASE_SIZE.X,
                Right = 201 + DrawableTile.HALF_BASE_SIZE.X
            };

            var safeMovement = new MarginPadding
            {
                Top = mapPadding.Top + DrawableTile.BASE_SIZE.Y * 4,
                Bottom = mapPadding.Bottom + DrawableTile.BASE_SIZE.Y * 4,
                Left = mapPadding.Left + DrawableTile.BASE_SIZE.X * 4,
                Right = mapPadding.Right + DrawableTile.BASE_SIZE.X * 4,
            };

            AddInternal(new AWBWNonRelativeContextMenuContainer()
            {
                RelativeSizeAxes = Axes.Both,
                Child = new AWBWTooltipContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Children = new Drawable[]
                    {
                        cameraControllerWithGrid = new CameraControllerWithGrid()
                        {
                            MaxScale = 8,
                            MapSpace = mapPadding,
                            MovementRegion = safeMovement,
                            RelativeSizeAxes = Axes.Both,
                            Child = Map = new GameMap(this),
                        },
                        WeatherController = new WeatherAnimationController(),
                        powerLayer = new Container
                        {
                            Position = new Vector2(-100, 0),
                            RelativeSizeAxes = Axes.Both
                        },
                        infoPopup = new DetailedInformationPopup(),
                        playerList = new ReplayPlayerList(this)
                        {
                            Anchor = Anchor.TopRight,
                            Origin = Anchor.TopRight,
                            RelativeSizeAxes = Axes.Y,
                            Size = new Vector2(PLAYER_LIST_WIDTH, 1)
                        },
                        barWidget = new MoveableReplayBarWidget(this),
                        Stats = new StatsHandler
                        {
                            RelativeSizeAxes = Axes.Both,
                            Position = new Vector2(-100, 0),
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                        },
                        //Above the player list and the control bar, as it follows the cursor and can
                        //end up flipped over either of them near the edge of the screen.
                        attackCalculatorPopup = new AttackCalculatorPopup(),
                        errorContainer = new BlockingLayer
                        {
                            BlockKeyEvents = false,
                            Size = new Vector2(300, 100),
                            Origin = Anchor.Centre,
                            Anchor = Anchor.Centre,
                            Masking = true,
                            CornerRadius = 10,
                            Children = new Drawable[]
                            {
                                new Box()
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Colour = new Color4(30, 30, 30, 200)
                                },
                                new TextFlowContainer()
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Anchor = Anchor.Centre,
                                    Origin = Anchor.Centre,
                                    TextAnchor = Anchor.Centre,
                                    Text = "An error has occurred.\nPlease press Esc to head back to the replay select screen."
                                }
                            }
                        },
                        loadingLayer = new ReplayLoadingLayer()
                    }
                }
            });

            Map.SetInfoPopup(infoPopup);
            Map.SetAttackCalculatorPopup(attackCalculatorPopup);

            Map.OnLoadComplete += _ => cameraControllerWithGrid.FitMapToSpace();

            AutoAdvanceDelay.BindValueChanged(x => currentAutoAdvanceDelay = x.NewValue * 1000);

            loadingLayer.Show();
            errorContainer.Hide();
        }

        [BackgroundDependencyLoader]
        private void load(AWBWConfigManager configManager)
        {
            skipEndTurnBindable = configManager.GetBindable<bool>(AWBWSetting.ReplaySkipEndTurn);
            shortenActionTooltipsBindable = configManager.GetBindable<bool>(AWBWSetting.ReplayShortenActionToolTips);
            showMovementArrowsBindable = configManager.GetBindable<bool>(AWBWSetting.ReplayShowMovementArrows);
            originalMapSkin = configManager.GetBindable<MapSkin>(AWBWSetting.MapSkin);
            originalBuildingSkin = configManager.GetBindable<BuildingSkin>(AWBWSetting.BuildingSkin);

            selectedMapSkin.BindTo(originalMapSkin);
            selectedBuildingSkin.BindTo(originalBuildingSkin);

            sonjaHPVisibility = configManager.GetBindable<SonjaHPVisibility>(AWBWSetting.SonjaHPVisiblity);
            sonjaHPVisibility.BindValueChanged(x => UpdateFogOfWar());

            ShowClock = configManager.GetBindable<bool>(AWBWSetting.ShowClock);

            ShowAnimationsWhenUnitsHidden = configManager.GetBindable<bool>(AWBWSetting.ShowAnimationsForHiddenActions);

            CurrentFogView.BindValueChanged(_ => UpdateFogOfWar());

            replayBarInPlayerList = configManager.GetBindable<bool>(AWBWSetting.ReplayCombineReplayListAndControlBar);
            replayBarInPlayerList.BindValueChanged(x =>
            {
                if (!x.NewValue)
                    barWidget.AnimateShow();
                else
                    barWidget.AnimateHide();
            }, true);

            Map.ScheduleSetToLoading();
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            WeatherController.CurrentWeather.BindTo(Map.CurrentWeather);
        }

        protected override void Update()
        {
            for (int i = 0; i < currentOngoingActions.Count; i++)
            {
                var ongoingAction = currentOngoingActions.Dequeue();

                if (ongoingAction.Current != null)
                {
                    if (!ongoingAction.Current.IsComplete(Time.Elapsed))
                    {
                        currentOngoingActions.Enqueue(ongoingAction);
                        continue;
                    }
                }

                while (true)
                {
                    try
                    {
                        if (!ongoingAction.MoveNext())
                        {
                            ongoingAction.Dispose();
                            break;
                        }
                    }
                    catch (Exception e)
                    {
                        if (notificationOverlay == null)
                            throw;

                        notificationOverlay.Post(new SimpleErrorNotification("Error occured when starting action: " + e.Message, e));
                        ongoingAction.Dispose();
                        break;
                    }

                    if (ongoingAction.Current == null || ongoingAction.Current.IsComplete(Time.Elapsed))
                        continue;

                    currentOngoingActions.Enqueue(ongoingAction);
                    break;
                }
            }

            if (autoAdvance.HasValue && currentOngoingActions.Count <= 0 && currentAutoAdvanceDelay > 0)
            {
                currentAutoAdvanceDelay -= Clock.ElapsedFrameTime;

                if (currentAutoAdvanceDelay <= 0)
                {
                    switch (autoAdvance)
                    {
                        case AWBWGlobalAction.PreviousTurn:
                            goToTurnWithIdxAndShowLastAction(CurrentTurnIndex.Value - 1);
                            break;

                        case AWBWGlobalAction.PreviousAction:
                            GoToPreviousAction();
                            break;

                        case AWBWGlobalAction.NextAction:
                            GoToNextAction();
                            break;

                        case AWBWGlobalAction.NextTurn:
                            goToTurnWithIdxAndShowLastAction(CurrentTurnIndex.Value + 1);
                            break;
                    }

                    //This is gross. But changing turns requires a schedule, and we want to ensure that things have settled.
                    Schedule(() => Schedule(() =>
                    {
                        currentAutoAdvanceDelay = AutoAdvanceDelay.Value * 1000;
                        cancelAutoAdvanceIfCantContinue();
                    }));
                }
            }
        }

        public void ClearReplay()
        {
            loadingLayer.Show();

            completeAllActions();

            HasLoadedReplay = false;
            currentTurn = null;
            CurrentTurnIndex.SetDefault();
            currentActionIndex = -1;
            replayData = null;

            Stats.ClearReadouts();
            Players?.Clear();
            registeredPowers?.Clear();
            endTurnDesyncs?.Clear();
            buildingDiscoveryController.Reset();
        }

        public void ScheduleLoadReplay(ReplayData replayData, ReplayMap map) => Schedule(() => LoadReplay(replayData, map));

        public void LoadReplay(ReplayData replayData, ReplayMap map)
        {
            Assert.IsTrue(ThreadSafety.IsUpdateThread, "loadReplay was not called on update thread.");

            try
            {
                if (this.replayData != null || HasLoadedReplay)
                    ClearReplay();

                this.replayData = replayData;
                replayMap = map;

                Players.Clear();
                foreach (var player in replayData.ReplayInfo.Players)
                    Players.Add(player.Key, new PlayerInfo(player.Value, countryStorage.SafeGetCountryByAWBWID(player.Value.CountryID)));

                currentTurn = replayData.TurnData[0];
                currentActionIndex = -1;
                CurrentTurnIndex.Value = 0;

                replayData.ApplyCOVariantChoices();
                setupActions();
                updatePlayerList(0, reset: true, undo: false);

                Map.SetToInitialGameState(this.replayData, map);

                //Schedule after children in order to ensure things have been processed.
                ScheduleAfterChildren(() =>
                {
                    HasLoadedReplay = true;
                    UpdateFogOfWar();
                    updatePlayerList(0, reset: false, undo: false);
                    cameraControllerWithGrid.FitMapToSpace();
                    CurrentTurnIndex.TriggerChange();
                    updateReplayBarActions();
                    updateReplayBarTurns();
                    loadingLayer.Hide();
                });
            }
            catch (Exception e)
            {
                ShowError(e, true);
            }
        }

        public void ShowError(Exception e, bool fatal)
        {
            if (notificationOverlay == null && fatal)
                throw new AggregateException("Failed to load Replay: " + e.Message, e);

            Schedule(() =>
            {
                if (fatal)
                {
                    loadingLayer.Hide();
                    errorContainer.Show();
                }

                notificationOverlay?.Post(new SimpleErrorNotification("Failed to load replay: " + e.Message, e) { ShowClickMessage = fatal });
            });
        }

        public void RunSetupActionsForTest(ReplayData replayData, ReplayMap map = null)
        {
            ClearReplay();

            this.replayData = replayData;
            replayMap = map;

            Players.Clear();
            foreach (var player in replayData.ReplayInfo.Players)
                Players.Add(player.Key, new PlayerInfo(player.Value, countryStorage.SafeGetCountryByAWBWID(player.Value.CountryID)));

            setupActions(logDesyncs: false);
        }

        /// <summary>
        /// Records which CO a player was really using, for the variants a replay cannot tell
        /// apart, and loads the replay again so everything is built from the new answer.
        /// </summary>
        /// <remarks>
        /// The setup pass cannot simply be run a second time. Each action keeps the state it needs
        /// to undo itself, built the first time it was set up, so setting it up again throws on
        /// its own leftovers. Reading the replay back gives a fresh set of actions, which is the
        /// only safe way to redo a pass that a CO's day to day feeds into.
        /// </remarks>
        public void SetCOVariant(long playerID, int coID, string coName)
        {
            if (replayData?.ReplayInfo?.Players == null || !replayData.ReplayInfo.Players.TryGetValue(playerID, out var player))
                return;

            player.COVariants ??= new Dictionary<int, string>();

            if (player.COVariants.TryGetValue(coID, out var current) && current == coName)
                return;

            player.COVariants[coID] = coName;

            var info = replayData.ReplayInfo;
            replayManager?.UpdateReplayInfo(info);

            if (replayManager == null)
                return;

            var returnToTurn = CurrentTurnIndex.Value;

            try
            {
                var reloaded = replayManager.GetReplayDataSync(info.ID);

                //Keep what we already know about this replay rather than the bare facts a fresh
                //read gives: usernames and the user's own choices are not in the file.
                reloaded.ReplayInfo = info;

                LoadReplay(reloaded, replayMap);

                if (returnToTurn > 0)
                    ScheduleAfterChildren(() => goToTurnWithIdxAndShowLastAction(returnToTurn));
            }
            catch (Exception e)
            {
                ShowError(e, false);
            }
        }

        private void setupActions(bool logDesyncs = true)
        {
            var setupContext = new ReplaySetupContext(buildingStorage, COStorage, replayData.ReplayInfo.Players, replayData.ReplayInfo.FundsPerBuilding);
            setupContext.InitialSetup(Stats, replayData);

            endTurnDesyncs = new Dictionary<int, EndTurnDesync>();

            hitPointChangesPerTurn = new List<Dictionary<long, (int, int)>>(replayData.TurnData.Count);
            for (int i = 0; i < replayData.TurnData.Count; i++)
                hitPointChangesPerTurn.Add(new Dictionary<long, (int, int)>());

            beliefTracker = new HitPointBeliefTracker(damageCalculator, unitStorage, COStorage, buildingStorage, terrainTileStorage);
            beliefTracker.Reset(replayMap);

            for (int i = 0; i < replayData.TurnData.Count; i++)
            {
                var nextTurn = replayData.TurnData[i];
                buildingDiscoveryController.RegisterNewTurn(setupContext);

                var hitPointsBefore = new Dictionary<long, float>();

                //Before anything syncs the context to it, so that the snapshot can still be told
                //apart from what the previous turn's actions added up to.
                beliefTracker.ObserveTurnStart(nextTurn, setupContext, i);

                if (i != 0)
                {
                    var desync = setupContext.FinishTurnAndCheckForDesyncs(Stats, nextTurn);
                    endTurnDesyncs.Add(i - 1, desync);

                    if (logDesyncs)
                    {
                        var log = desync.WriteDesyncReport();
                        if (!string.IsNullOrEmpty(log))
                            Logger.Log(log);
                    }
                }

                try
                {
                    setupContext.SetupForTurn(nextTurn, i);

                    var changesThisTurn = hitPointChangesPerTurn[i];

                    if (nextTurn.Actions == null || nextTurn.Actions.Count == 0)
                        continue;

                    for (int j = 0; j < setupContext.CurrentTurn.Actions.Count; j++)
                    {
                        hitPointsBefore.Clear();
                        foreach (var unit in setupContext.Units)
                            hitPointsBefore[unit.Key] = unit.Value.HitPoints ?? 0;

                        setupContext.CurrentActionIndex = j;
                        var action = nextTurn.Actions[j];

                        //Before, so that an attack is measured against the world it was launched
                        //into rather than the wreckage it leaves.
                        beliefTracker.BeforeAction(setupContext, action);

                        action.SetupAndUpdate(this, setupContext);
                        action.SuccessfullySetup = true;

                        recordHitPointChanges(changesThisTurn, hitPointsBefore, setupContext.Units, j);
                        beliefTracker.ObserveUnits(setupContext, i, j);
                    }
                }
                catch (Exception e)
                {
                    Logger.Error(e, $"Failed to setup turn {i}.");
                }
            }

            //Check to see if the replay properly ends, but only on versions that have actions.
            if (replayData.ReplayInfo.ReplayVersion >= 2)
                setupContext.AddGameOverAction();

            //The economy window is a side panel: if it can't be worked out, the replay should still play.
            try
            {
                Stats.TurnEconomies = ReplayEconomy.FromReplay(replayData, buildingStorage, COStorage);
            }
            catch (Exception e)
            {
                Logger.Error(e, "Failed to work out the replay's economy.");
                Stats.TurnEconomies = new List<TurnEconomy>();
            }
        }

        /// <summary>
        /// Notes every unit whose hit points this action altered, so that <see cref="TryGetExactHitPoints"/>
        /// can later tell whether a turn's starting snapshot still describes a unit.
        /// </summary>
        private static void recordHitPointChanges(Dictionary<long, (int First, int Last)> changes, Dictionary<long, float> before, Dictionary<long, ReplayUnit> after, int actionIndex)
        {
            foreach (var unit in after)
            {
                //A unit that did not exist before this action counts as changed: its hit points did
                //not come from this turn's starting snapshot either.
                if (before.TryGetValue(unit.Key, out var previous) && previous == (unit.Value.HitPoints ?? 0))
                    continue;

                changes[unit.Key] = changes.TryGetValue(unit.Key, out var range) ? (range.First, actionIndex) : (actionIndex, actionIndex);
            }
        }

        /// <summary>
        /// The exact, fractional hit points of a unit at the current point in the replay, when they can
        /// be known at all.
        /// </summary>
        /// <remarks>
        /// Actions only ever report hit points as integers - the ceiling of the real value - so the real
        /// value is only ever written down in a turn's starting snapshot. A unit whose hit points changed
        /// during the current turn is therefore resolved from the *next* turn's snapshot. That fails in
        /// two cases: the unit is changed again later in this turn, so the value in between was never
        /// recorded anywhere; or this is the last turn, and no snapshot follows it.
        /// </remarks>
        /// <summary>
        /// What a person watching the game could work out about a unit's real hit points at this
        /// point in the replay, rather than the exact figure <see cref="TryGetExactHitPoints"/>
        /// recovers from the snapshots. Null for a unit the replay has not introduced yet.
        /// </summary>
        public HitPointBelief GetHitPointBelief(long unitID) =>
            beliefTracker?.GetBelief(unitID, CurrentTurnIndex.Value, currentActionIndex);

        /// <summary>
        /// The same, at an arbitrary point in the replay rather than wherever playback has reached.
        /// </summary>
        public HitPointBelief GetHitPointBelief(long unitID, int turnIndex, int actionIndex) =>
            beliefTracker?.GetBelief(unitID, turnIndex, actionIndex);

        public bool TryGetExactHitPoints(long unitID, out float hitPoints)
        {
            hitPoints = 0;

            if (replayData?.TurnData == null || hitPointChangesPerTurn == null)
                return false;

            var turnIndex = CurrentTurnIndex.Value;

            if (turnIndex < 0 || turnIndex >= hitPointChangesPerTurn.Count)
                return false;

            //Nothing has touched this unit yet this turn, so the turn's own snapshot still describes it.
            if (!hitPointChangesPerTurn[turnIndex].TryGetValue(unitID, out var range) || currentActionIndex < range.First)
                return tryGetHitPointsFromTurn(turnIndex, unitID, out hitPoints);

            //Something changes them again before the turn is out, so this intermediate value is lost.
            if (currentActionIndex < range.Last)
                return false;

            return tryGetHitPointsFromTurn(turnIndex + 1, unitID, out hitPoints);
        }

        private bool tryGetHitPointsFromTurn(int turnIndex, long unitID, out float hitPoints)
        {
            hitPoints = 0;

            if (turnIndex < 0 || turnIndex >= replayData.TurnData.Count)
                return false;

            var units = replayData.TurnData[turnIndex].ReplayUnit;

            if (units == null || !units.TryGetValue(unitID, out var unit) || !unit.HitPoints.HasValue)
                return false;

            hitPoints = unit.HitPoints.Value;
            return true;
        }

        public (int, int) GetLastTurnAndLastAction()
        {
            if (replayData == null || replayData.TurnData == null)
                return (0, 0);

            var lastTurn = replayData.TurnData.Count - 1;
            var lastAction = (replayData.TurnData[lastTurn].Actions?.Count ?? 0) - 1;

            return (lastTurn, lastAction);
        }

        public bool HasNextTurn() => HasLoadedReplay && CurrentTurnIndex.Value + 1 < replayData.TurnData.Count;
        public bool HasPreviousTurn() => HasLoadedReplay && CurrentTurnIndex.Value > 0;

        public bool HasNextAction()
        {
            if (!HasLoadedReplay)
                return false;

            if (CurrentTurnIndex.Value + 1 < replayData.TurnData.Count)
                return true;

            //Todo: Should this be allowed to be null?
            if (currentTurn.Actions == null)
                return false;

            return currentActionIndex + 1 < currentTurn.Actions.Count;
        }

        public string GetNextActionName()
        {
            if (!HasNextAction())
                return null;

            if (currentTurn?.Actions != null)
            {
                if (currentActionIndex >= 0 && currentActionIndex < currentTurn.Actions.Count)
                {
                    var currentAction = currentTurn.Actions[currentActionIndex];

                    if (!currentAction.SuccessfullySetup)
                        return "Next Action is Corrupted";

                    if (currentAction is EndTurnAction)
                    {
                        if (HasNextTurn())
                        {
                            var nextTurn = replayData.TurnData[CurrentTurnIndex.Value + 1];
                            return nextTurn.Actions != null && nextTurn.Actions.Count > 0 ? nextTurn.Actions[0].GetReadibleName(this, shortenActionTooltipsBindable.Value) : "Next Turn";
                        }

                        return null;
                    }
                }

                if (currentActionIndex + 1 < currentTurn.Actions.Count)
                {
                    var currentAction = currentTurn.Actions[currentActionIndex + 1];
                    if (!currentAction.SuccessfullySetup)
                        return "Next Action is Corrupted";
                    return currentAction.GetReadibleName(this, shortenActionTooltipsBindable.Value);
                }
            }

            return "Next Turn";
        }

        public string GetPreviousActionName()
        {
            if (!HasPreviousAction())
                return null;

            if (currentActionIndex >= 0)
            {
                var currentAction = currentTurn.Actions[currentActionIndex];
                if (!currentAction.SuccessfullySetup)
                    return "Prev Action is Corrupted";

                return currentAction.GetReadibleName(this, shortenActionTooltipsBindable.Value);
            }

            return "Previous Turn";
        }

        //Todo: Update when we can undo turns
        public bool HasPreviousAction()
        {
            if (!HasLoadedReplay)
                return false;

            if (currentActionIndex >= 0)
                return true;

            return CurrentTurnIndex.Value > 0;
        }

        public void GoToNextAction()
        {
            Stats.CloseAllStats();

            if (currentTurn.Actions == null)
            {
                //Todo: Maybe some notification to say no actions occured?
                goToTurnWithIdx(CurrentTurnIndex.Value + 1, true);
                return;
            }

            if (currentActionIndex >= 0)
            {
                var currentAction = currentTurn.Actions[currentActionIndex];

                if (currentAction is EndTurnAction)
                {
                    completeAllActions();
                    return; //Wait for end turn action to do its thing
                }
            }

            completeAllActions();

            if (currentActionIndex < currentTurn.Actions.Count - 1)
            {
                currentActionIndex++;
                var action = currentTurn.Actions[currentActionIndex];

                if (skipEndTurnBindable.Value && action is EndTurnAction)
                {
                    goToTurnWithIdx(CurrentTurnIndex.Value + 1, false);
                    return;
                }

                if (action == null)
                {
                    GoToNextAction();
                    return;
                }

                if (!action.SuccessfullySetup)
                {
                    GoToNextTurn();
                    return;
                }

                try
                {
                    var performAction = action.PerformAction(this).GetEnumerator();
                    currentOngoingActions.Enqueue(performAction);
                }
                catch (Exception e)
                {
                    if (notificationOverlay == null)
                        throw;

                    notificationOverlay.Post(new SimpleErrorNotification("Error occured when starting action: " + e.Message, e));
                }
            }
            else if (CurrentTurnIndex.Value < replayData.TurnData.Count - 1)
            {
                goToTurnWithIdx(CurrentTurnIndex.Value + 1, false);
                return;
            }

            updateReplayBarActions();
        }

        public void GoToPreviousAction()
        {
            Stats.CloseAllStats();
            completeAllActions();

            if (currentTurn.Actions == null || currentActionIndex < 0)
            {
                if (CurrentTurnIndex.Value == 0)
                    return;

                var previousTurnIndex = CurrentTurnIndex.Value - 1;
                var turn = replayData.TurnData[previousTurnIndex];

                if (turn.Actions == null || turn.Actions.Count == 0 || !turn.Actions.Last().SuccessfullySetup)
                {
                    goToTurnWithIdx(previousTurnIndex, true);
                    return;
                }

                currentTurn = turn;
                CurrentTurnIndex.Value -= 1;
                currentActionIndex = turn.Actions.Count - 1;

                try
                {
                    if (endTurnDesyncs.TryGetValue(previousTurnIndex, out var desync))
                        desync.UndoDesync(this);
                }
                catch (Exception e)
                {
                    if (notificationOverlay == null)
                        throw;

                    notificationOverlay.Post(new SimpleErrorNotification($"Error occured when undoing turn: {CurrentTurnIndex.Value + 1}", e));
                }

                ScheduleAfterChildren(() =>
                {
                    updatePlayerList(previousTurnIndex, false, true);
                    updateReplayBarActions();
                });

                var lastAction = turn.Actions[^1];

                if (lastAction is not EndTurnAction)
                    return;
            }

            try
            {
                currentTurn.Actions[currentActionIndex].UndoAction(this);

                if (currentActionIndex == 0)
                    Stats.SetStatsToTurn(CurrentTurnIndex.Value);
            }
            catch (Exception e)
            {
                if (notificationOverlay == null)
                    throw;

                notificationOverlay.Post(new SimpleErrorNotification("Error occured when undoing action: " + e.Message, e));
            }

            currentActionIndex--;

            updateReplayBarActions();
        }

        public bool HasOngoingAction() => currentOngoingActions.Count > 0;

        private void completeAllActions()
        {
            if (currentOngoingActions.Count <= 0)
                return;

            foreach (var ongoingAction in currentOngoingActions)
            {
                do
                {
                    if (ongoingAction.Current?.Transformable != null)
                    {
                        ongoingAction.Current.Transformable.FinishTransforms(true);
                        if (ongoingAction.Current.Transformable.LifetimeEnd != double.MaxValue)
                            ongoingAction.Current.Transformable.Expire();
                    }
                } while (ongoingAction.MoveNext());
            }
        }

        public void HideLoad() => loadingLayer.Hide();

        public void GoToNextTurn(bool completeActions = true) => goToTurnWithIdx(CurrentTurnIndex.Value + 1, completeActions);
        public void GoToPreviousTurn(bool completeActions = true) => goToTurnWithIdx(CurrentTurnIndex.Value - 1, completeActions);
        public void RestartTurn(bool completeActions = true) => goToTurnWithIdx(CurrentTurnIndex.Value, completeActions);
        public void GoToTurn(int turnIdx, bool completeActions = true) => goToTurnWithIdx(turnIdx, completeActions);

        private void goToTurnWithIdxAndShowLastAction(int turnIdx)
        {
            Stats.CloseAllStats();
            turnIdx = Math.Clamp(turnIdx, 0, replayData.TurnData.Count - 1);

            //We do not have a state to go to on the last turn so fake it by quickly advancing through everything
            if (turnIdx == replayData.TurnData.Count - 1)
            {
                goToTurnWithIdx(turnIdx, true);

                ScheduleAfterChildren(() =>
                {
                    while (currentActionIndex < currentTurn.Actions.Count - 2)
                        GoToNextAction();

                    GoToNextAction();
                    completeAllActions();
                    ClearAllEffects();
                });
                return;
            }

            goToTurnWithIdx(turnIdx + 1, true);
            ScheduleAfterChildren(() =>
            {
                GoToPreviousAction();
                completeAllActions();
                ClearAllEffects();
            });
        }

        private void goToTurnWithIdx(int turnIdx, bool completeActions)
        {
            Stats.CloseAllStats();
            if (completeActions)
                completeAllActions();

            turnIdx = Math.Clamp(turnIdx, 0, replayData.TurnData.Count - 1);

            currentActionIndex = -1;
            currentTurn = replayData.TurnData[turnIdx];
            CurrentTurnIndex.Value = turnIdx;

            Map.ScheduleUpdateToGameState(currentTurn, UpdateFogOfWar);
            Stats.SetStatsToTurn(turnIdx);
            ScheduleAfterChildren(() =>
            {
                buildingDiscoveryController.SetDiscoveries(turnIdx, Map);
                updatePlayerList(turnIdx, false, false);
                updateReplayBarActions();
            });
        }

        private void updatePlayerList(int turnIdx, bool reset, bool undo)
        {
            foreach (var player in Players)
            {
                var unitValue = 0;
                var unitCount = 0;
                var propertyValue = 0;

                if (HasLoadedReplay)
                {
                    foreach (var unit in Map.GetDrawableUnitsFromPlayer(player.Key))
                    {
                        unitCount++;
                        unitValue += ReplayActionHelper.CalculateUnitCost(unit, player.Value.ActiveCO.Value.CO?.DayToDayPower, null);
                    }

                    foreach (var building in Map.GetDrawableBuildingsForPlayer(player.Key))
                    {
                        if (!building.BuildingTile.GivesMoneyWhenCaptured)
                            continue;

                        propertyValue += replayData.ReplayInfo.FundsPerBuilding + player.Value.ActiveCO.Value.CO.DayToDayPower.PropertyFundIncrease;
                    }
                }

                var activePower = GetActivePowerForPlayer(player.Key);

                ActiveCOPower powerType;
                if (activePower != null)
                    powerType = activePower.IsSuperPower ? ActiveCOPower.Super : ActiveCOPower.Normal;
                else
                    powerType = currentTurn.Players[player.Key]?.COPowerOn ?? ActiveCOPower.None;

                if (undo)
                    player.Value.UpdateUndo(currentTurn.Players[player.Key], COStorage, turnIdx, unitCount, unitValue, propertyValue, powerType);
                else
                    player.Value.UpdateTurn(currentTurn.Players[player.Key], COStorage, turnIdx, unitCount, unitValue, propertyValue, powerType);
            }

            if (reset)
            {
                playerList.CreateNewListForPlayers(Players, this, replayData.ReplayInfo.ReplayVersion <= 0, replayData.ReplayInfo.TeamMatch);
                updateReplayBarTurns();
                playerList.SetGameHasFog(replayData.ReplayInfo.Fog);
            }

            playerList.SortList(currentTurn.ActivePlayerID, turnIdx);
            if (HasLoadedReplay)
                playerList.UpdateTerrainName();
        }

        public void UpdateFogOfWar()
        {
            if (replayData == null)
                return;

            //Every action that can move the reinforcement reach field also lands here — powers starting
            //and expiring most of all, which is what moves MoveCostPerTile and MovementRangeIncrease.
            Map?.MarkReinforcementReachDirty();

            //Sonja HP Check
            foreach (var player in Players)
            {
                if (!player.Value.ActiveCO.Value.CO.DayToDayPower.HiddenHP)
                    continue;

                bool hideHP;

                switch (sonjaHPVisibility.Value)
                {
                    case SonjaHPVisibility.AlwaysVisible:
                        hideHP = false;
                        break;

                    case SonjaHPVisibility.AlwaysHidden:
                        hideHP = true;
                        break;

                    case SonjaHPVisibility.VisibleWithVision:
                    {
                        if (CurrentFogView.Value is string fogTeam)
                            hideHP = fogTeam.IsNullOrEmpty() ? !player.Value.OnSameTeam(ActivePlayer) : player.Value.Team != fogTeam;
                        else
                            hideHP = player.Key != (long)CurrentFogView.Value;
                        break;
                    }

                    default:
                        throw new Exception("Sonja HP visibility was set to an invalid value");
                }

                foreach (var unit in Map.GetDrawableUnitsFromPlayer(player.Key))
                    unit.HideHP = hideHP;
            }

            if (!replayData.ReplayInfo.Fog)
            {
                //Todo: We don't need to clear this all the time
                Map.ClearFog(false, true);
                playerList.ShowAllHiddenInformation();
                return;
            }

            var fogView = CurrentFogView.Value;

            if (fogView is long fogPlayer)
            {
                calculateFogForPlayer(fogPlayer, true);
                playerList.SetHiddenInformation(null, fogPlayer);
                return;
            }

            var team = CurrentFogView.Value as string;

            if (team != "")
                playerList.SetHiddenInformation(team, -1);
            else
                playerList.SetHiddenInformation(ActivePlayer.Team, ActivePlayer.ID);

            if (team == "" || ActivePlayer.Team == team)
            {
                calculateFogForPlayer(currentTurn.ActivePlayerID, true);
                team = currentTurn.ActiveTeam;
            }
            else
                Map.ClearFog(true, false);

            if (!team.IsNullOrEmpty())
            {
                foreach (var player in replayData.ReplayInfo.Players)
                {
                    if (player.Value.TeamName != team || player.Key == currentTurn.ActivePlayerID)
                        continue;

                    calculateFogForPlayer(player.Key, false);
                }
            }
        }

        private void calculateFogForPlayer(long playerID, bool resetFog)
        {
            var dayToDayPower = Players[playerID].ActiveCO.Value.CO.DayToDayPower;
            var action = GetActivePowerForPlayer(playerID);
            var sightRangeModifier = dayToDayPower.SightIncrease + (action?.SightRangeIncrease ?? 0);

            if (Map.CurrentWeather.Value == WeatherType.Rain)
                sightRangeModifier -= 1;

            Map.UpdateFogOfWar(playerID, sightRangeModifier, action?.COPower.SeeIntoHiddenTiles ?? false, resetFog);
        }

        public void AddGenericActionAnimation(Drawable animatingDrawable) => powerLayer.Add(animatingDrawable);

        public bool SkipEndTurnPopup() => skipEndTurnBindable.Value;

        public bool ShouldPlayerActionBeHidden(ReplayUnit unit)
        {
            if (Map.TryGetDrawableUnit(unit.ID, out var drawableUnit))
                return ShouldPlayerActionBeHidden(unit.Position.HasValue ? unit.Position.Value : drawableUnit.MapPosition, drawableUnit.UnitData.MovementType == MovementType.Air);

            if (!unit.Position.HasValue)
                throw new Exception("Unit does not have a position and cannot be used to check for hidden actions");

            return ShouldPlayerActionBeHidden(unit.Position.Value, unit.UnitName != null && Map.GetUnitDataForUnitName(unit.UnitName).MovementType == MovementType.Air);
        }

        public bool ShouldPlayerActionBeHidden(Vector2I position, bool isAirUnit)
        {
            if (Map.RevealUnknownInformation.Value)
                return false;

            if (IsFogOnActivePlayer())
                return false;

            return Map.IsTileFoggy(position, isAirUnit);
        }

        public bool ShouldPlayerActionBeHidden(Vector2I position, PlayerInfo player, bool isAirUnit)
        {
            if (Map.RevealUnknownInformation.Value)
                return false;

            var activeFog = CurrentFogView.Value;

            if (activeFog is string team)
            {
                //Dropdown value cannot be null, so we used this instead.
                if (team == "")
                    return true;

                if (player.Team == team)
                    return true;
            }
            else if (player.ID == (long)activeFog)
                return true;

            return Map.IsTileFoggy(position, isAirUnit);
        }

        public bool IsFogOnActivePlayer()
        {
            var activeFog = CurrentFogView.Value;

            if (activeFog is string team)
            {
                //Dropdown value cannot be null, so we used this instead.
                if (team == "")
                    return true;

                return ActivePlayer.Team == team;
            }

            return ActivePlayer.ID == (long)activeFog;
        }

        public void RegisterPower(PowerAction power, ReplaySetupContext context)
        {
            int endTurn = context.CurrentTurnIndex;

            for (int i = endTurn + 1; i < replayData.TurnData.Count; i++)
            {
                if (replayData.TurnData[i].ActivePlayerID != context.CurrentTurn.ActivePlayerID)
                    continue;

                endTurn = i;
                break;
            }

            //We didn't find a next turn for the player
            if (endTurn == context.CurrentTurnIndex)
                endTurn = Players[context.ActivePlayerID].EliminatedOn ?? replayData.TurnData.Count;

            registeredPowers.Add(new RegisteredPower
            {
                PlayerID = context.CurrentTurn.ActivePlayerID,
                TurnStart = context.CurrentTurnIndex,
                ActionStart = context.CurrentActionIndex,
                TurnEnd = endTurn,
                Power = power
            });
        }

        /// <summary>
        /// Gathers everything <see cref="DamageCalculator"/> needs about two units as they stand
        /// right now. Returns null where either unit has no owner, which cargo does not.
        /// </summary>
        /// <param name="isCounterAttack">
        /// True when this is the defender hitting back. Only Sonja makes that differ.
        /// </param>
        /// <param name="attackerPosition">
        /// The tile the attack is launched from, where that is not where the attacker is standing.
        /// A direct unit walks up to its target before firing, and it is the tile it stops on that
        /// defends it when the counterattack lands.
        /// </param>
        public AttackSituation CreateAttackSituation(DrawableUnit attacker, DrawableUnit defender, bool isCounterAttack = false, Vector2I? attackerPosition = null)
        {
            if (attacker?.OwnerID == null || defender?.OwnerID == null)
                return null;

            if (!Players.TryGetValue(attacker.OwnerID.Value, out var attackingPlayer) ||
                !Players.TryGetValue(defender.OwnerID.Value, out var defendingPlayer))
                return null;

            return new AttackSituation
            {
                Attacker = createCombatantState(attacker, attackingPlayer, attackerPosition ?? attacker.MapPosition),
                Defender = createCombatantState(defender, defendingPlayer, defender.MapPosition),
                IsCounterAttack = isCounterAttack
            };
        }

        private CombatantState createCombatantState(DrawableUnit unit, PlayerInfo player, Vector2I position)
        {
            return new CombatantState
            {
                Unit = unit.UnitData,
                HitPoints = unit.HealthPoints.Value,
                Ammo = unit.Ammo.Value,
                CO = player.ActiveCO.Value.CO?.Name,
                BaseCO = player.ActiveCO.Value.CO?.VariantOf,
                CounterAttackPower = player.ActiveCO.Value.CO?.GetCounterAttackPower(player.ActivePower.Value) ?? 1,
                Power = player.ActivePower.Value,
                ComTowers = Map.CountBuildingsForPlayer("ComTower", player.ID),
                Cities = Map.CountBuildingsForPlayer("City", player.ID),
                Funds = player.Funds.Value,
                Terrain = Map.GetDamageTerrainAt(position),
                TerrainStars = Map.GetTerrainDefenceAt(position)
            };
        }

        public PowerAction GetActivePowerForPlayer(long playerID)
        {
            var power = registeredPowers.FirstOrDefault(x =>
            {
                if (x.PlayerID != playerID)
                    return false;

                if (CurrentTurnIndex.Value < x.TurnStart || CurrentTurnIndex.Value >= x.TurnEnd)
                    return false;

                if (CurrentTurnIndex.Value != x.TurnStart)
                    return true;

                return currentActionIndex >= x.ActionStart;
            });

            return power.Power;
        }

        public PowerAction GetActivePowerForContext(ReplaySetupContext context)
        {
            var activePlayer = replayData.TurnData[context.CurrentTurnIndex].ActivePlayerID;

            var power = registeredPowers.FirstOrDefault(x =>
            {
                if (x.PlayerID != activePlayer)
                    return false;

                if (context.CurrentTurnIndex < x.TurnStart || context.CurrentTurnIndex >= x.TurnEnd)
                    return false;

                if (context.CurrentTurnIndex != x.TurnStart)
                    return true;

                return context.CurrentActionIndex >= x.ActionStart;
            });

            return power.Power;
        }

        public void ToggleAutoAdvance(AWBWGlobalAction action)
        {
            if (autoAdvance == action)
            {
                CancelAutoAdvance();
                return;
            }

            if (autoAdvance.HasValue)
            {
                barWidget.CancelAutoAdvance(autoAdvance.Value);
                playerList.ReplayBarWidget.CancelAutoAdvance(autoAdvance.Value);
            }

            autoAdvance = action;
            currentAutoAdvanceDelay = AutoAdvanceDelay.Value * 1000;

            barWidget.StartAutoAdvance(action);
            playerList.ReplayBarWidget.StartAutoAdvance(action);

            cancelAutoAdvanceIfCantContinue();
        }

        private void cancelAutoAdvanceIfCantContinue()
        {
            switch (autoAdvance)
            {
                case AWBWGlobalAction.PreviousTurn:
                    if (!HasPreviousTurn())
                        CancelAutoAdvance();
                    break;

                case AWBWGlobalAction.PreviousAction:
                    if (!HasPreviousAction())
                        CancelAutoAdvance();
                    break;

                case AWBWGlobalAction.NextAction:
                    if (!HasNextAction())
                        CancelAutoAdvance();
                    break;

                case AWBWGlobalAction.NextTurn:
                    if (!HasNextTurn())
                        CancelAutoAdvance();
                    break;
            }
        }

        public void CancelAutoAdvance()
        {
            if (autoAdvance.HasValue)
            {
                barWidget.CancelAutoAdvance(autoAdvance.Value);
                playerList.ReplayBarWidget.CancelAutoAdvance(autoAdvance.Value);
            }

            barWidget.SetSliderVisibility(false);
            playerList.ReplayBarWidget.SetSliderVisibility(false);
            autoAdvance = null;
        }

        private void updateReplayBarActions()
        {
            barWidget.UpdateActions();
            playerList.ReplayBarWidget.UpdateActions();
        }

        private void updateReplayBarTurns()
        {
            barWidget.UpdateTurns(replayData.TurnData, CurrentTurnIndex.Value);
            playerList.ReplayBarWidget.UpdateTurns(replayData.TurnData, CurrentTurnIndex.Value);
        }

        public void ClearAllEffects()
        {
            powerLayer.Clear();
            Map.ClearAllEffects();
        }

        private struct RegisteredPower
        {
            public long PlayerID;

            public int TurnStart;
            public int TurnEnd;
            public int ActionStart;

            public PowerAction Power;
        }
    }
}
