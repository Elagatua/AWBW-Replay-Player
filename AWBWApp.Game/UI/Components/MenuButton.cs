using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.UserInterface;
using osuTK;
using osuTK.Graphics;

namespace AWBWApp.Game.UI.Components
{
    /// <summary>
    /// The large rounded button of the main menu and the screens it leads to.
    /// </summary>
    public partial class MenuButton : BasicButton
    {
        public static readonly Color4 STANDARD_COLOUR = new Color4(42, 91, 139, 255);
        public static readonly Color4 EXIT_COLOUR = new Color4(140, 42, 42, 255);

        /// <param name="exit">Whether the button leaves the screen, which colours it red.</param>
        public MenuButton(bool exit = false)
        {
            Anchor = Anchor.TopCentre;
            Origin = Anchor.TopCentre;

            RelativeSizeAxes = Axes.X;
            Size = new Vector2(1, 40);

            BackgroundColour = exit ? EXIT_COLOUR : STANDARD_COLOUR;
            HoverColour = BackgroundColour.Lighten(0.1f);

            SpriteText.Colour = Color4.White;

            Masking = true;
            CornerRadius = 5;
            BorderColour = Color4.Black;
            BorderThickness = 3;
        }
    }
}
