using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AWBWApp.Game.API.Replay;
using AWBWApp.Game.UI.Components;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input.Events;
using osuTK;
using osuTK.Graphics;

namespace AWBWApp.Game.UI.Tools
{
    /// <summary>
    /// A replay in the Opener Analyzer's pickers, with the name of its map looked up once up front.
    /// </summary>
    public class PickableReplay
    {
        public readonly ReplayInfo Info;
        public readonly string MapName;

        /// <summary>
        /// Each player's first vehicle and the day it was bought, in turn order, e.g. "D5 B-Copter vs D4 Artillery".
        /// Null until the replay has been read. Only set it from the update thread.
        /// </summary>
        public readonly Bindable<string> Opening = new Bindable<string>();

        public PickableReplay(ReplayInfo info, string mapName)
        {
            Info = info;
            MapName = mapName;
        }
    }

    /// <summary>
    /// A map, and the one on one games in the library that were played on it.
    /// </summary>
    public class MapChoice
    {
        public readonly long MapID;
        public readonly string Name;
        public readonly List<PickableReplay> Games;

        public MapChoice(long mapID, string name, List<PickableReplay> games)
        {
            MapID = mapID;
            Name = name;
            Games = games;
        }
    }

    /// <summary>
    /// A titled panel with a search box over a list of things to pick one of, and room underneath for what comes after the pick.
    /// </summary>
    public abstract partial class PickerPanel<T> : CompositeDrawable
        where T : class
    {
        public T Selected { get; private set; }

        protected static readonly Color4 TEXT_COLOUR = new Color4(26, 35, 44, 255);

        //Drawing every item of a large library at once is slow, and nobody scrolls that far: search instead.
        private const int max_shown = 200;

        private static readonly Color4 panel_colour = new Color4(230, 230, 230, 255);

        protected readonly FillFlowContainer Footer;

        private List<T> items = new List<T>();
        private readonly BasicTextBox search;
        private readonly SpriteText countText;
        private readonly FillFlowContainer<ListEntry> list;

        protected PickerPanel(string heading, string searchPlaceholder)
        {
            RelativeSizeAxes = Axes.Both;
            Masking = true;
            CornerRadius = 8;
            BorderColour = Color4.Black;
            BorderThickness = 3;

            InternalChildren = new Drawable[]
            {
                new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = panel_colour
                },
                new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding(10),
                    Child = new GridContainer
                    {
                        RelativeSizeAxes = Axes.Both,
                        RowDimensions = new[]
                        {
                            new Dimension(GridSizeMode.AutoSize),
                            new Dimension(GridSizeMode.AutoSize),
                            new Dimension(),
                            new Dimension(GridSizeMode.AutoSize)
                        },
                        Content = new[]
                        {
                            new Drawable[]
                            {
                                new SpriteText
                                {
                                    Colour = TEXT_COLOUR,
                                    Font = FontUsage.Default.With(size: 26),
                                    Text = heading,
                                    Margin = new MarginPadding { Bottom = 5 }
                                }
                            },
                            new Drawable[]
                            {
                                new FillFlowContainer
                                {
                                    RelativeSizeAxes = Axes.X,
                                    AutoSizeAxes = Axes.Y,
                                    Direction = FillDirection.Vertical,
                                    Spacing = new Vector2(0, 3),
                                    Margin = new MarginPadding { Bottom = 5 },
                                    Children = new Drawable[]
                                    {
                                        search = new BasicTextBox
                                        {
                                            RelativeSizeAxes = Axes.X,
                                            Height = 30,
                                            PlaceholderText = searchPlaceholder
                                        },
                                        countText = new SpriteText
                                        {
                                            Colour = TEXT_COLOUR,
                                            Font = FontUsage.Default.With(size: 14)
                                        }
                                    }
                                }
                            },
                            new Drawable[]
                            {
                                new BasicScrollContainer
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    ScrollbarOverlapsContent = false,
                                    Child = list = new FillFlowContainer<ListEntry>
                                    {
                                        RelativeSizeAxes = Axes.X,
                                        AutoSizeAxes = Axes.Y,
                                        Direction = FillDirection.Vertical,
                                        Spacing = new Vector2(0, 3)
                                    }
                                }
                            },
                            new Drawable[]
                            {
                                Footer = new FillFlowContainer
                                {
                                    RelativeSizeAxes = Axes.X,
                                    AutoSizeAxes = Axes.Y,
                                    Direction = FillDirection.Vertical,
                                    Spacing = new Vector2(0, 5)
                                }
                            }
                        }
                    }
                }
            };

            search.Current.BindValueChanged(_ => refresh());
        }

        /// <summary>
        /// Replaces what can be picked, and clears the pick.
        /// </summary>
        public void SetItems(List<T> newItems)
        {
            items = newItems;
            Selected = null;
            refresh();
            OnSelected(null);
        }

        /// <summary>
        /// Whether one search word appears in any of the item's searchable fields. Every word typed has to.
        /// </summary>
        protected abstract bool IsMatch(T item, string term);

        protected abstract (string Title, string Subtitle) Describe(T item);

        /// <summary>
        /// An optional third line for the item, for something that is worked out after the list is shown.
        /// </summary>
        protected virtual IBindable<string> GetDetail(T item) => null;

        /// <summary>
        /// What the count line says when there is nothing to pick from at all.
        /// </summary>
        protected abstract string NothingToPickText { get; }

        protected abstract string Noun { get; }

        /// <param name="item">The new pick, or null when the pick has been cleared.</param>
        protected abstract void OnSelected(T item);

        private void refresh()
        {
            var terms = (search.Current.Value ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var matches = items.Where(x => terms.All(term => IsMatch(x, term))).ToList();

            list.Clear();

            foreach (var item in matches.Take(max_shown))
            {
                var (title, subtitle) = Describe(item);
                list.Add(new ListEntry(item, title, subtitle, GetDetail(item), item == Selected) { Action = () => select(item) });
            }

            if (items.Count == 0)
                countText.Text = NothingToPickText;
            else if (matches.Count > max_shown)
                countText.Text = $"Showing {max_shown} of {matches.Count} {Noun}. Search to narrow them down.";
            else
                countText.Text = $"{matches.Count} {Noun}";
        }

        private void select(T item)
        {
            Selected = item;

            foreach (var entry in list)
                entry.Selected = entry.Item == item;

            OnSelected(item);
        }

        protected static bool Contains(string text, string term) => text?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false;

        private partial class ListEntry : ClickableContainer
        {
            private static readonly Color4 entry_colour = new Color4(205, 205, 205, 255);
            private static readonly Color4 selected_colour = new Color4(120, 165, 210, 255);

            public readonly T Item;
            private readonly Box background;

            public bool Selected
            {
                set => background.FadeColour(value ? selected_colour : entry_colour, 100);
            }

            //A bound copy, so the framework unbinds it when this entry is thrown away by a new search.
            private readonly IBindable<string> detail;

            public ListEntry(T item, string title, string subtitle, IBindable<string> detailSource, bool selected)
            {
                Item = item;

                SpriteText detailText;

                RelativeSizeAxes = Axes.X;
                AutoSizeAxes = Axes.Y;
                Masking = true;
                CornerRadius = 4;

                Children = new Drawable[]
                {
                    background = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = selected ? selected_colour : entry_colour
                    },
                    new FillFlowContainer
                    {
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                        Direction = FillDirection.Vertical,
                        Padding = new MarginPadding { Horizontal = 6, Vertical = 3 },
                        Children = new Drawable[]
                        {
                            new SpriteText
                            {
                                RelativeSizeAxes = Axes.X,
                                Truncate = true,
                                Colour = TEXT_COLOUR,
                                Font = FontUsage.Default.With(size: 17),
                                Text = title
                            },
                            new SpriteText
                            {
                                RelativeSizeAxes = Axes.X,
                                Truncate = true,
                                Colour = TEXT_COLOUR.Opacity(0.8f),
                                Font = FontUsage.Default.With(size: 14),
                                Text = subtitle
                            },
                            detailText = new SpriteText
                            {
                                RelativeSizeAxes = Axes.X,
                                Truncate = true,
                                Colour = TEXT_COLOUR.Opacity(0.8f),
                                Font = FontUsage.Default.With(size: 14),
                                Alpha = detailSource == null ? 0 : 1
                            }
                        }
                    }
                };

                if (detailSource != null)
                {
                    detail = detailSource.GetBoundCopy();
                    detail.BindValueChanged(x => detailText.Text = x.NewValue ?? "", true);
                }
            }

            protected override bool OnHover(HoverEvent e)
            {
                this.FadeTo(0.85f, 100);
                return base.OnHover(e);
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                this.FadeTo(1, 100);
                base.OnHoverLost(e);
            }
        }
    }

    /// <summary>
    /// The maps of the library's one on one games, most played first.
    /// </summary>
    public partial class MapPickerPanel : PickerPanel<MapChoice>
    {
        public Action<MapChoice> MapChanged;

        public MapPickerPanel(List<MapChoice> maps)
            : base("Map", "Search by map name or ID")
        {
            SetItems(maps);
        }

        protected override string NothingToPickText => "No one on one replays imported yet.";

        protected override string Noun => "maps";

        protected override bool IsMatch(MapChoice item, string term) =>
            Contains(item.Name, term) || item.MapID.ToString(CultureInfo.InvariantCulture).Contains(term, StringComparison.Ordinal);

        protected override (string Title, string Subtitle) Describe(MapChoice item) =>
            (item.Name, $"{item.Games.Count} {(item.Games.Count == 1 ? "game" : "games")}   ·   Map ID {item.MapID}");

        protected override void OnSelected(MapChoice item)
        {
            if (item != null)
                MapChanged?.Invoke(item);
        }
    }

    /// <summary>
    /// The games on the picked map, then a choice between the picked game's two players.
    /// </summary>
    public partial class ReplayPickerPanel : PickerPanel<PickableReplay>
    {
        public long? SelectedPlayer { get; private set; }

        public Action SelectionChanged;

        private readonly SpriteText playerPrompt;
        private readonly FillFlowContainer playerChoices;

        public ReplayPickerPanel(string heading)
            : base(heading, "Search by game, player or ID")
        {
            Footer.Margin = new MarginPadding { Top = 10 };
            Footer.AddRange(new Drawable[]
            {
                playerPrompt = new SpriteText
                {
                    Colour = TEXT_COLOUR,
                    Font = FontUsage.Default.With(size: 18)
                },
                playerChoices = new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Horizontal,
                    Spacing = new Vector2(10, 0)
                }
            });

            SetItems(new List<PickableReplay>());
        }

        protected override string NothingToPickText => "Pick a map first.";

        protected override string Noun => "games";

        protected override bool IsMatch(PickableReplay item, string term)
        {
            if (item.Info.ID.ToString(CultureInfo.InvariantCulture).Contains(term, StringComparison.Ordinal))
                return true;

            return Contains(item.Info.GetDisplayName(), term) || item.Info.Players.Values.Any(x => Contains(x.GetUIFriendlyUsername(), term));
        }

        protected override IBindable<string> GetDetail(PickableReplay item) => item.Opening;

        protected override (string Title, string Subtitle) Describe(PickableReplay item)
        {
            var players = string.Join(" vs ", orderedPlayers(item.Info).Select(x => x.GetUIFriendlyUsername()));
            return (item.Info.GetDisplayName(), $"{players}   ·   {item.Info.EndDate.ToShortDateString()}   ·   ID {item.Info.ID}");
        }

        protected override void OnSelected(PickableReplay item)
        {
            SelectedPlayer = null;
            playerChoices.Clear();

            if (item == null)
                playerPrompt.Text = "";
            else
            {
                playerPrompt.Text = "Pick a player:";

                foreach (var user in orderedPlayers(item.Info))
                {
                    var position = OpenerAnalyzerScreen.TurnPosition(item.Info.Players.Values, user.ID);
                    var userID = user.ID;

                    playerChoices.Add(new PlayerChoice(userID, $"P{position + 1}: {user.GetUIFriendlyUsername()}")
                    {
                        Action = () => selectPlayer(userID)
                    });
                }
            }

            SelectionChanged?.Invoke();
        }

        private void selectPlayer(long playerID)
        {
            SelectedPlayer = playerID;

            foreach (var choice in playerChoices.OfType<PlayerChoice>())
                choice.Selected = choice.PlayerID == playerID;

            SelectionChanged?.Invoke();
        }

        private static IEnumerable<ReplayUser> orderedPlayers(ReplayInfo info) => info.Players.Values.OrderBy(x => x.RoundOrder);

        private partial class PlayerChoice : BasicButton
        {
            public readonly long PlayerID;

            public bool Selected
            {
                set
                {
                    BackgroundColour = value ? MenuButton.STANDARD_COLOUR.Lighten(0.4f) : MenuButton.STANDARD_COLOUR;
                    BorderThickness = value ? 3 : 0;
                }
            }

            public PlayerChoice(long playerID, string text)
            {
                PlayerID = playerID;
                Size = new Vector2(220, 35);
                Text = text;
                BackgroundColour = MenuButton.STANDARD_COLOUR;
                HoverColour = BackgroundColour.Lighten(0.1f);
                SpriteText.Colour = Color4.White;
                Masking = true;
                CornerRadius = 4;
                BorderColour = Color4.Black;
            }
        }
    }
}
