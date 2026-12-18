using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AWBWApp.Game.API.Replay;
using AWBWApp.Game.Game.Building;
using AWBWApp.Game.Game.COs;
using AWBWApp.Game.Game.Country;
using AWBWApp.Game.Game.Logic;
using AWBWApp.Game.Game.Units;
using AWBWApp.Game.IO;
using AWBWApp.Game.UI.Components;
using AWBWApp.Game.UI.Replay;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using osu.Framework.Logging;
using osu.Framework.Screens;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace AWBWApp.Game.UI.Tools
{
    /// <summary>
    /// Compares the economies of two players from two different one on one replays: a player is picked from each, and both
    /// players' economy tables are shown side by side, each measuring its income lead against the other. The whole of each
    /// replay is used, and neither map is loaded.
    /// </summary>
    public partial class OpenerAnalyzerScreen : EscapeableScreen
    {
        [Resolved]
        private ReplayManager replayManager { get; set; }

        [Resolved]
        private BuildingStorage buildingStorage { get; set; }

        [Resolved]
        private COStorage coStorage { get; set; }

        [Resolved]
        private CountryStorage countryStorage { get; set; }

        [Resolved]
        private MapFileStorage mapStorage { get; set; }

        [Resolved]
        private UnitStorage unitStorage { get; set; }

        private static readonly Color4 text_colour = new Color4(26, 35, 44, 255);

        private MapPickerPanel mapPicker;
        private ReplayPickerPanel pickerA;
        private ReplayPickerPanel pickerB;
        private MenuButton compareButton;

        private Container selectionView;
        private Container comparisonView;
        private FillFlowContainer comparisonFlow;
        private SpriteText statusText;

        private CancellationTokenSource loadCancellation;

        [BackgroundDependencyLoader]
        private void load()
        {
            //Only one on one games: the lead anchors on each player being P1 or P2.
            var replays = replayManager.GetAllKnownReplays()
                                       .Where(x => x.Players != null && x.Players.Count == 2)
                                       .OrderByDescending(x => x.EndDate)
                                       .Select(x => new PickableReplay(x, mapStorage.Get(x.MapId)?.TerrainName ?? "[Missing Map]"))
                                       .ToList();

            var maps = replays.GroupBy(x => x.Info.MapId)
                              .Select(x => new MapChoice(x.Key, x.First().MapName, x.ToList()))
                              .OrderByDescending(x => x.Games.Count)
                              .ThenBy(x => x.Name)
                              .ToList();

            InternalChildren = new Drawable[]
            {
                ToolsScreen.CreateBackground(),
                new SpriteText
                {
                    Anchor = Anchor.TopCentre,
                    Origin = Anchor.TopCentre,
                    Position = new Vector2(0, 15),
                    Colour = text_colour,
                    Font = FontUsage.Default.With(size: 40),
                    Text = "Opener Analyzer"
                },
                new MenuButton(true)
                {
                    Anchor = Anchor.TopLeft,
                    Origin = Anchor.TopLeft,
                    RelativeSizeAxes = Axes.None,
                    Size = new Vector2(120, 40),
                    Position = new Vector2(15, 15),
                    Text = "Back",
                    Action = this.Exit
                },
                selectionView = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding { Top = 70, Bottom = 70, Horizontal = 30 },
                    Children = new Drawable[]
                    {
                        new GridContainer
                        {
                            RelativeSizeAxes = Axes.Both,
                            ColumnDimensions = new[]
                            {
                                new Dimension(GridSizeMode.Relative, 0.26f),
                                new Dimension(GridSizeMode.Absolute, 20),
                                new Dimension(),
                                new Dimension(GridSizeMode.Absolute, 20),
                                new Dimension()
                            },
                            Content = new[]
                            {
                                new Drawable[]
                                {
                                    mapPicker = new MapPickerPanel(maps) { MapChanged = mapChanged },
                                    null,
                                    pickerA = new ReplayPickerPanel("First Player") { SelectionChanged = updateCompareButton },
                                    null,
                                    pickerB = new ReplayPickerPanel("Second Player") { SelectionChanged = updateCompareButton }
                                }
                            }
                        },
                        compareButton = new MenuButton
                        {
                            Anchor = Anchor.BottomCentre,
                            Origin = Anchor.TopCentre,
                            RelativeSizeAxes = Axes.None,
                            Size = new Vector2(300, 45),
                            Position = new Vector2(0, 15),
                            Text = "Compare",
                            Action = compare
                        }
                    }
                },
                comparisonView = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding { Top = 80, Bottom = 70 },
                    Alpha = 0,
                    Children = new Drawable[]
                    {
                        statusText = new SpriteText
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            Colour = text_colour,
                            Font = FontUsage.Default.With(size: 24)
                        },
                        comparisonFlow = new FillFlowContainer
                        {
                            Anchor = Anchor.TopCentre,
                            Origin = Anchor.TopCentre,
                            AutoSizeAxes = Axes.Both,
                            Direction = FillDirection.Horizontal,
                            Spacing = new Vector2(40, 0)
                        },
                        new MenuButton
                        {
                            Anchor = Anchor.BottomCentre,
                            Origin = Anchor.TopCentre,
                            RelativeSizeAxes = Axes.None,
                            Size = new Vector2(300, 45),
                            Position = new Vector2(0, 15),
                            Text = "Change Selection",
                            Action = showSelection
                        }
                    }
                }
            };

            updateCompareButton();
        }

        /// <summary>
        /// Both players come from games on the picked map, so a new map starts both picks over.
        /// </summary>
        private void mapChanged(MapChoice map)
        {
            pickerA.SetItems(map.Games);
            pickerB.SetItems(map.Games);
            updateCompareButton();
            readOpenings(map.Games);
        }

        /// <summary>
        /// Openings already read, by replay ID. Kept for as long as the program runs, so a map picked a second time, even
        /// on a later visit to this screen, shows them at once.
        /// </summary>
        private static readonly ConcurrentDictionary<long, string> opening_cache = new ConcurrentDictionary<long, string>();

        private CancellationTokenSource openingsCancellation;

        public override bool OnExiting(ScreenExitEvent e)
        {
            openingsCancellation?.Cancel();
            loadCancellation?.Cancel();
            return base.OnExiting(e);
        }

        /// <summary>
        /// Reads each game on the map in the background, newest first, to fill in its players' first vehicles. Reading a
        /// replay means parsing the whole file, so this is done only for the map that was picked.
        /// </summary>
        private void readOpenings(List<PickableReplay> games)
        {
            openingsCancellation?.Cancel();
            var cancellation = openingsCancellation = new CancellationTokenSource();

            var toRead = new List<PickableReplay>();

            foreach (var game in games)
            {
                if (opening_cache.TryGetValue(game.Info.ID, out var cached))
                    game.Opening.Value = cached;
                else
                {
                    if (game.Opening.Value == null)
                        game.Opening.Value = "Reading first vehicles...";
                    toRead.Add(game);
                }
            }

            if (toRead.Count == 0)
                return;

            Task.Run(async () =>
            {
                foreach (var game in toRead)
                {
                    if (cancellation.IsCancellationRequested)
                        return;

                    string opening;

                    try
                    {
                        var data = await replayManager.GetReplayData(game.Info).ConfigureAwait(false);
                        opening = data == null ? "Replay file not found." : DescribeOpening(data, isVehicle);
                        opening_cache[game.Info.ID] = opening;
                    }
                    catch (Exception e)
                    {
                        Logger.Error(e, $"Opener Analyzer failed to read replay `{game.Info.ID}`'s first vehicles.");
                        opening = "Could not read this replay.";
                    }

                    Schedule(() => game.Opening.Value = opening);
                }
            }, cancellation.Token);
        }

        /// <summary>
        /// Foot soldiers are not vehicles: everything that does not move as infantry or mech is.
        /// </summary>
        private bool isVehicle(string unitName) =>
            !unitStorage.TryGetUnitByCode(unitName, out var unit) || (unit.MovementType & (MovementType.LightInf | MovementType.HeavyInf)) == 0;

        /// <summary>
        /// "D5 B-Copter vs D4 Artillery": each player's first vehicle and the day they bought it, in turn order.
        /// </summary>
        public static string DescribeOpening(ReplayData data, Func<string, bool> isVehicle)
        {
            var firsts = ReplayEconomy.FirstVehicles(data, isVehicle);

            return string.Join(" vs ", data.ReplayInfo.Players.Values.OrderBy(x => x.RoundOrder).Select(x =>
                firsts.TryGetValue(x.ID, out var first) ? $"D{first.Day} {first.UnitName}" : "No vehicle"));
        }

        private void updateCompareButton()
        {
            var ready = pickerA.SelectedPlayer.HasValue && pickerB.SelectedPlayer.HasValue;
            compareButton.Enabled.Value = ready;
            compareButton.FadeTo(ready ? 1 : 0.5f, 150);
        }

        protected override bool OnKeyDown(KeyDownEvent e)
        {
            //Escape steps back from the comparison to the pickers before it leaves the screen.
            if (e.Key == Key.Escape && comparisonView.Alpha > 0)
            {
                showSelection();
                return true;
            }

            return base.OnKeyDown(e);
        }

        private void showSelection()
        {
            loadCancellation?.Cancel();
            comparisonView.FadeOut(150);
            selectionView.FadeIn(150);
        }

        private void compare()
        {
            if (!pickerA.SelectedPlayer.HasValue || !pickerB.SelectedPlayer.HasValue)
                return;

            var a = (pickerA.Selected.Info, pickerA.SelectedPlayer.Value);
            var b = (pickerB.Selected.Info, pickerB.SelectedPlayer.Value);

            selectionView.FadeOut(150);
            comparisonView.FadeIn(150);
            comparisonFlow.Clear();
            statusText.Text = "Loading replays...";
            statusText.Show();

            loadCancellation?.Cancel();
            var cancellation = loadCancellation = new CancellationTokenSource();

            Task.Run(async () =>
            {
                try
                {
                    var sideA = await loadSide(a.Item1, a.Item2).ConfigureAwait(false);
                    var sideB = await loadSide(b.Item1, b.Item2).ConfigureAwait(false);

                    Schedule(() =>
                    {
                        if (!cancellation.IsCancellationRequested)
                            showComparison(sideA, sideB);
                    });
                }
                catch (Exception e)
                {
                    Logger.Error(e, "Opener Analyzer failed to load a replay.");

                    Schedule(() =>
                    {
                        if (!cancellation.IsCancellationRequested)
                            statusText.Text = $"Failed to load a replay: {e.Message}";
                    });
                }
            }, cancellation.Token);
        }

        /// <summary>
        /// Reads one replay and works out the picked player's economy. Plain data only, so it can run off the update thread.
        /// </summary>
        private async Task<Side> loadSide(ReplayInfo info, long playerID)
        {
            var data = await replayManager.GetReplayData(info).ConfigureAwait(false);

            if (data == null)
                throw new Exception($"Replay `{info.ID}` was not found. Was the file deleted?");

            data.ApplyCOVariantChoices();

            var economies = ReplayEconomy.FromReplay(data, buildingStorage, coStorage);

            return new Side
            {
                Replay = data.ReplayInfo,
                User = data.ReplayInfo.Players[playerID],
                FirstTurn = data.TurnData[0].Players[playerID],
                Position = TurnPosition(data.ReplayInfo.Players.Values, playerID),
                Days = ReplayEconomy.ForPlayer(economies, playerID, int.MaxValue, int.MaxValue)
            };
        }

        /// <summary>
        /// 0 for the player who moves first on each day, 1 for the second.
        /// </summary>
        public static int TurnPosition(IEnumerable<ReplayUser> players, long playerID) => players.OrderBy(x => x.RoundOrder).ToList().FindIndex(x => x.ID == playerID);

        private void showComparison(Side a, Side b)
        {
            statusText.Hide();
            comparisonFlow.Clear();

            comparisonFlow.Add(createColumn(a, b));
            comparisonFlow.Add(createColumn(b, a));
        }

        private Drawable createColumn(Side side, Side opponent)
        {
            var player = new PlayerInfo(side.User, countryStorage.SafeGetCountryByAWBWID(side.User.CountryID));
            player.UpdateTurn(side.FirstTurn, coStorage, 0, 0, 0, 0, ActiveCOPower.None);

            var popup = new EconomyStatsPopup(player, side.Days, opponent.Days, ReplayEconomy.GetTiming(side.Position, opponent.Position), closeable: false)
            {
                Anchor = Anchor.TopCentre,
                Origin = Anchor.TopCentre
            };

            //The popup grows itself by 15% as it opens.
            var width = popup.Width * 1.15f;

            return new FillFlowContainer
            {
                Width = width,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 8),
                Children = new Drawable[]
                {
                    new SpriteText
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        RelativeSizeAxes = Axes.X,
                        Truncate = true,
                        Colour = text_colour,
                        Font = FontUsage.Default.With(size: 20),
                        Text = $"P{side.Position + 1} in {side.Replay.GetDisplayName()}"
                    },
                    popup
                }
            };
        }

        private class Side
        {
            public ReplayInfo Replay;
            public ReplayUser User;
            public ReplayUserTurn FirstTurn;
            public int Position;
            public List<PlayerEconomyDay> Days;
        }
    }
}
