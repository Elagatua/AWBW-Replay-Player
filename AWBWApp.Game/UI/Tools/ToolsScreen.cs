using AWBWApp.Game.UI.Components;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Screens;
using osuTK;
using osuTK.Graphics;

namespace AWBWApp.Game.UI.Tools
{
    /// <summary>
    /// The menu of analysis tools, reached from the main menu.
    /// </summary>
    public partial class ToolsScreen : EscapeableScreen
    {
        public static readonly Color4 BACKGROUND_COLOUR = new Color4(232, 209, 153, 255);

        public ToolsScreen()
        {
            InternalChildren = new Drawable[]
            {
                CreateBackground(),
                new FillFlowContainer
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Direction = FillDirection.Vertical,
                    AutoSizeAxes = Axes.Y,
                    Spacing = new Vector2(0, 10),
                    Width = 400,
                    Children = new Drawable[]
                    {
                        CreateTitle("Tools"),
                        new MenuButton
                        {
                            Text = "Opener Analyzer",
                            Action = () => this.Push(new OpenerAnalyzerScreen())
                        },
                        new MenuButton(true)
                        {
                            Text = "Back",
                            Margin = new MarginPadding { Top = 20 },
                            Action = () => this.Exit()
                        }
                    }
                }
            };
        }

        /// <summary>
        /// The main menu's backdrop: its sand colour with the moving grid over it.
        /// </summary>
        public static Drawable CreateBackground() => new Container
        {
            RelativeSizeAxes = Axes.Both,
            Children = new Drawable[]
            {
                new Box
                {
                    Colour = BACKGROUND_COLOUR,
                    RelativeSizeAxes = Axes.Both,
                },
                new MovingGrid
                {
                    GridColor = new Color4(100, 100, 100, 255),
                    RelativeSizeAxes = Axes.Both,
                    Spacing = new Vector2(30),
                    Velocity = new Vector2(11, 9)
                }
            }
        };

        public static Drawable CreateTitle(string text) => new SpriteText
        {
            Anchor = Anchor.TopCentre,
            Origin = Anchor.TopCentre,
            Margin = new MarginPadding { Bottom = 10 },
            Colour = new Color4(26, 35, 44, 255),
            Font = FontUsage.Default.With(size: 48),
            Text = text
        };
    }
}
