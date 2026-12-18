using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AWBWApp.Game.Game.Logic;
using AWBWApp.Game.Game.Tile;
using AWBWApp.Game.Game.Units;
using AWBWApp.Game.Helpers;
using AWBWApp.Game.UI.Components;
using AWBWApp.Game.UI.Components.Tooltip;
using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Animations;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using osuTK;
using osuTK.Graphics;

namespace AWBWApp.Game.UI.Replay
{
    /// <summary>
    /// A table of one player's economy, a row per turn they played: the units they bought, the property income they started
    /// the turn with, and the running total of that income. Given an opponent, it also shows how far ahead the player's
    /// income is of theirs.
    /// </summary>
    public partial class EconomyStatsPopup : TooltipContainer, IPlayerStatsWindow
    {
        public long PlayerID { get; }

        public bool IsClosing { get; private set; }

        private const float day_column_width = 45;

        //Fits about four bought units to a line before wrapping.
        private const float units_column_width = 160;
        private const float income_column_width = 75;
        private const float total_column_width = 95;
        private const float lead_column_width = 95;
        private const float header_height = 40;

        private static readonly Color4 text_colour = new Color4(20, 20, 20, 255);
        private static readonly Color4 ahead_colour = new Color4(0, 115, 0, 255);
        private static readonly Color4 behind_colour = new Color4(170, 0, 0, 255);
        private static readonly Color4 row_colour = new Color4(200, 200, 200, 255);
        private static readonly Color4 alternate_row_colour = new Color4(215, 215, 215, 255);
        private static readonly Color4 column_header_colour = new Color4(170, 170, 170, 255);

        private readonly EconomyScrollContainer scrollContainer;

        /// <param name="days">The player's rows, from <see cref="ReplayEconomy.ForPlayer"/>.</param>
        /// <param name="opponentDays">The rows of the player to measure the income lead against. Without them there is no lead column.</param>
        /// <param name="timing">When the opponent is paid relative to the player, which decides what their lead is measured against.</param>
        /// <param name="closeable">Whether the window has a close button.</param>
        public EconomyStatsPopup(PlayerInfo player, IReadOnlyList<PlayerEconomyDay> days, IReadOnlyList<PlayerEconomyDay> opponentDays = null,
                                 OpponentTiming timing = OpponentTiming.After, bool closeable = true)
        {
            PlayerID = player.ID;

            var showLead = opponentDays != null;
            var opponentTotals = showLead ? ReplayEconomy.TotalsByDay(opponentDays) : null;

            AutoSizeAxes = Axes.Y;
            Width = day_column_width + units_column_width + income_column_width + total_column_width + (showLead ? lead_column_width : 0);
            Anchor = Anchor.Centre;
            Origin = Anchor.Centre;

            Masking = true;
            CornerRadius = 8;

            var headerColor = Color4Extensions.FromHex(player.Country.Value.Colours["playerList"]).Darken(0.1f);
            var borderColor = headerColor.Darken(0.2f);

            var rows = new MaxSizeScrollContainer<Drawable>.SizeCacheFillFlowContainer<Drawable>()
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 2)
            };

            for (int i = 0; i < days.Count; i++)
            {
                var day = days[i];
                var lead = showLead ? ReplayEconomy.CalculateIncomeLead(day.Day, day.TotalIncome, opponentTotals, timing) : null;

                rows.Add(new EconomyRow(day.Day, day.BoughtUnits, player.Country.Value.UnitPath, day.StartingIncome, day.TotalIncome, showLead, lead,
                    i % 2 == 0 ? row_colour : alternate_row_colour));
            }

            if (days.Count == 0)
            {
                rows.Add(new SpriteText
                {
                    Anchor = Anchor.TopCentre,
                    Origin = Anchor.TopCentre,
                    Margin = new MarginPadding { Vertical = 5 },
                    Font = FontUsage.Default.With(size: 18),
                    Colour = text_colour,
                    Text = "This player has not had a turn yet."
                });
            }

            Children = new Drawable[]
            {
                new Box()
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = new Color4(230, 230, 230, 255)
                },
                new EndGamePlayerListItem(player, false, headerColor, borderColor, Color4.White, false)
                {
                    Size = new Vector2(1, header_height),
                    Position = Vector2.Zero
                },
                new StandardCloseButton()
                {
                    ButtonColour = Color4.White,
                    Anchor = Anchor.TopRight,
                    Origin = Anchor.TopRight,
                    Padding = new MarginPadding { Top = 10, Right = 5 },
                    Action = Close,
                    Alpha = closeable ? 1 : 0
                },
                new ColumnHeaders(showLead)
                {
                    Position = new Vector2(0, header_height)
                },
                scrollContainer = new EconomyScrollContainer(Direction.Vertical, rows)
                {
                    BackgroundColour = Color4.Transparent,
                    Position = new Vector2(0, header_height + ColumnHeaders.HEIGHT),
                    Margin = new MarginPadding { Bottom = 5 },
                    RelativeSizeAxes = Axes.X,
                    MaxHeight = 400
                }
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            Open();

            //The latest day is the one people open this to look at.
            ScheduleAfterChildren(() => scrollContainer.ScrollToEnd());
        }

        public void Open()
        {
            scrollContainer.ScrollbarVisible = false;
            scrollContainer.ScrollbarOverlapsContent = true;
            this.FadeInFromZero(300, Easing.OutQuint);
            this.ScaleTo(new Vector2(0.5f, 0f)).ScaleTo(new Vector2(1.15f), 500, Easing.OutQuint).OnComplete(x =>
            {
                x.scrollContainer.ScrollbarVisible = true;
                x.scrollContainer.ScrollbarOverlapsContent = false;
            });
        }

        public void Close()
        {
            IsClosing = true;
            scrollContainer.ScrollbarVisible = false;
            scrollContainer.ScrollbarOverlapsContent = true;
            this.FadeOut(300, Easing.OutQuint);
            this.ScaleTo(Vector2.Zero, 500, Easing.OutQuint);
            Expire();
        }

        protected override bool OnHover(HoverEvent e) => true;

        protected override ITooltip CreateTooltip() => new TextToolTip();

        private static string formatFunds(long funds) => funds.ToString("N0", CultureInfo.InvariantCulture);

        //The units column takes what is left, so it is the one that gives way to the scrollbar.
        private static Dimension[] columnDimensions(bool showLead)
        {
            var dimensions = new List<Dimension>
            {
                new Dimension(GridSizeMode.Absolute, day_column_width),
                new Dimension(),
                new Dimension(GridSizeMode.Absolute, income_column_width),
                new Dimension(GridSizeMode.Absolute, total_column_width)
            };

            if (showLead)
                dimensions.Add(new Dimension(GridSizeMode.Absolute, lead_column_width));

            return dimensions.ToArray();
        }

        private static SpriteText createCellText(string text, Anchor anchor, float size = 18) => new SpriteText
        {
            Anchor = anchor,
            Origin = anchor,
            Margin = new MarginPadding { Horizontal = 5 },
            Font = FontUsage.Default.With(size: size),
            Colour = text_colour,
            Text = text
        };

        private partial class EconomyScrollContainer : MaxSizeScrollContainer<Drawable>
        {
            public EconomyScrollContainer(Direction direction, SizeCacheFillFlowContainer<Drawable> itemsFlow)
                : base(direction, itemsFlow)
            {
            }

            public void ScrollToEnd() => ContentContainer.ScrollToEnd(false);

            protected override ScrollContainer<Drawable> CreateScrollContainer(Direction direction) =>
                new BasicScrollContainer(direction)
                {
                    ScrollbarOverlapsContent = false,
                };
        }

        private partial class ColumnHeaders : CompositeDrawable
        {
            public const float HEIGHT = 22;

            public ColumnHeaders(bool showLead)
            {
                RelativeSizeAxes = Axes.X;
                Height = HEIGHT;

                InternalChildren = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = column_header_colour
                    },
                    new GridContainer
                    {
                        RelativeSizeAxes = Axes.Both,
                        ColumnDimensions = columnDimensions(showLead),
                        Content = new[]
                        {
                            new Drawable[]
                            {
                                createCellText("Day", Anchor.CentreLeft, 16),
                                createCellText("Units Bought", Anchor.CentreLeft, 16),
                                createCellText("Income", Anchor.CentreRight, 16),
                                createCellText("Total Income", Anchor.CentreRight, 16),
                                new TooltipSpriteText
                                {
                                    Anchor = Anchor.CentreRight,
                                    Origin = Anchor.CentreRight,
                                    Margin = new MarginPadding { Horizontal = 5 },
                                    Font = FontUsage.Default.With(size: 16),
                                    Colour = text_colour,
                                    Text = "Income Lead",
                                    Tooltip = "How far ahead (+) or behind (-) of the opponent this player's total income is.\n"
                                              + "Measured against the midpoint between the opponent's totals either side of this turn,\n"
                                              + "or against their total for the same day when both are paid at the same point in it.\n"
                                              + $"Blank for the first {ReplayEconomy.LEAD_OMITTED_DAYS} days, and where the opponent's totals aren't known."
                                }
                            }.Take(showLead ? 5 : 4).ToArray()
                        }
                    }
                };
            }
        }

        private partial class EconomyRow : CompositeDrawable
        {
            public EconomyRow(int day, List<(string UnitName, int Count)> boughtUnits, string countryPath, int startingIncome, long totalIncome, bool showLead, long? lead,
                              Color4 background)
            {
                RelativeSizeAxes = Axes.X;
                AutoSizeAxes = Axes.Y;

                Drawable unitsCell;

                if (boughtUnits.Count == 0)
                    unitsCell = createCellText("-", Anchor.CentreLeft);
                else
                {
                    unitsCell = new FillFlowContainer
                    {
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        Direction = FillDirection.Full,
                        Spacing = new Vector2(6, 0),
                        Padding = new MarginPadding { Horizontal = 3 },
                        Children = boughtUnits.Select(x => new BoughtUnit(x.UnitName, countryPath, x.Count)).ToArray()
                    };
                }

                InternalChildren = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = background
                    },
                    new GridContainer
                    {
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                        ColumnDimensions = columnDimensions(showLead),
                        RowDimensions = new[] { new Dimension(GridSizeMode.AutoSize, minSize: 22) },
                        Content = new[]
                        {
                            new[]
                            {
                                createCellText(day.ToString(CultureInfo.InvariantCulture), Anchor.CentreLeft),
                                unitsCell,
                                createCellText(formatFunds(startingIncome), Anchor.CentreRight),
                                createCellText(formatFunds(totalIncome), Anchor.CentreRight),
                                createLeadCell(lead)
                            }.Take(showLead ? 5 : 4).ToArray()
                        }
                    }
                };
            }

            private static Drawable createLeadCell(long? lead)
            {
                if (lead == null)
                    return createCellText("-", Anchor.CentreRight);

                var cell = createCellText((lead > 0 ? "+" : "") + formatFunds(lead.Value), Anchor.CentreRight);
                cell.Colour = lead > 0 ? ahead_colour : lead < 0 ? behind_colour : text_colour;
                return cell;
            }
        }

        private partial class TooltipSpriteText : SpriteText, IHasTooltip
        {
            public string Tooltip;

            public LocalisableString TooltipText => Tooltip;
        }

        private partial class BoughtUnit : FillFlowContainer, IHasTooltip
        {
            private readonly TextureAnimation spriteAnimation;
            private readonly string unitName;
            private readonly string countryPath;

            public BoughtUnit(string unitName, string countryPath, int count)
            {
                this.unitName = unitName;
                this.countryPath = countryPath;

                AutoSizeAxes = Axes.X;
                Height = 22;
                Direction = FillDirection.Horizontal;
                Spacing = new Vector2(1, 0);

                Children = new Drawable[]
                {
                    spriteAnimation = new TextureAnimation
                    {
                        Size = DrawableTile.BASE_SIZE,
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        Loop = true
                    },
                    new SpriteText
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        Font = FontUsage.Default.With(size: 16),
                        Colour = text_colour,
                        Text = $"x{count}"
                    }
                };
            }

            [BackgroundDependencyLoader]
            private void load(NearestNeighbourTextureStore textureStore, UnitStorage unitStorage)
            {
                var unitData = unitStorage.GetUnitByCode(unitName);
                textureStore.LoadIntoAnimation($"{countryPath}/{unitData.IdleAnimation.Texture}", spriteAnimation, unitData.IdleAnimation.Frames, unitData.IdleAnimation.FrameOffset);
            }

            public LocalisableString TooltipText => unitName;
        }
    }
}
