using System;
using AWBWApp.Game.Game.Logic;
using AWBWApp.Game.Game.Units;
using AWBWApp.Game.Helpers;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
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
    /// The reinforcement reach controls, docked into the player list column.
    /// </summary>
    /// <remarks>
    /// These were menu entries first. Changing the measured unit meant three levels of submenu every
    /// time, which is too much friction for a setting you want to flick between while reading a
    /// position — so the menu keeps only the on/off toggle and the rest lives here, in view, one click
    /// away. The panel hides itself when the overlay is off, and because it sits inside the player
    /// list it follows "Swap Sides" without knowing anything about it.
    /// </remarks>
    public partial class ReinforcementReachPanel : Container
    {
        private readonly FillFlowContainer<SpriteChoice> unitChoices;
        private readonly FillFlowContainer<SpriteChoice> seamChoices;
        private readonly FillFlowContainer<TextChoice> transportChoices;

        private Bindable<bool> showOverlay;
        private Bindable<string> measuredUnit;
        private Bindable<bool> pipeSeamsAsPlains;
        private Bindable<ReinforcementReachTransports> transports;

        [Resolved(CanBeNull = true)]
        private IBindable<MapSkin> mapSkin { get; set; }

        [Resolved(CanBeNull = true)]
        private IBindable<BuildingSkin> buildingSkin { get; set; }

        public ReinforcementReachPanel()
        {
            RelativeSizeAxes = Axes.X;
            AutoSizeAxes = Axes.Y;
            Masking = true;
            CornerRadius = 3;
            Alpha = 0;

            Children = new Drawable[]
            {
                new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = Color4.Black,
                    Alpha = 0.5f
                },
                new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Padding = new MarginPadding { Horizontal = 4, Vertical = 5 },
                    Spacing = new Vector2(0, 3),
                    Children = new Drawable[]
                    {
                        header("Reinforcement Reach", 13, 210),
                        unitChoices = choiceRow<SpriteChoice>(),
                        header("Pipe Seams", 11, 170),
                        seamChoices = choiceRow<SpriteChoice>(),
                        header("Transports", 11, 170),
                        transportChoices = choiceRow<TextChoice>()
                    }
                }
            };
        }

        private static SpriteText header(string text, float size, byte brightness) => new SpriteText
        {
            Anchor = Anchor.TopCentre,
            Origin = Anchor.TopCentre,
            Colour = new Color4(brightness, brightness, brightness, 255),
            Font = FontUsage.Default.With(size: size),
            Text = text
        };

        private static FillFlowContainer<T> choiceRow<T>() where T : Drawable => new FillFlowContainer<T>
        {
            Anchor = Anchor.TopCentre,
            Origin = Anchor.TopCentre,
            AutoSizeAxes = Axes.Both,
            Direction = FillDirection.Horizontal,
            Spacing = new Vector2(4, 0)
        };

        [BackgroundDependencyLoader]
        private void load(AWBWConfigManager configManager, UnitStorage unitStorage)
        {
            showOverlay = configManager.GetBindable<bool>(AWBWSetting.ReplayShowReinforcementReach);
            measuredUnit = configManager.GetBindable<string>(AWBWSetting.ReinforcementReachUnit);
            pipeSeamsAsPlains = configManager.GetBindable<bool>(AWBWSetting.ReinforcementReachPipeSeamsAsPlains);
            transports = configManager.GetBindable<ReinforcementReachTransports>(AWBWSetting.ReinforcementReachTransports);

            foreach (var code in GameMap.MEASURABLE_UNITS)
            {
                //Throws on a code that is not in Units.json, which is what should happen if that list
                //and the data ever disagree.
                var unit = unitStorage.GetUnitByCode(code);
                unitChoices.Add(new SpriteChoice(unit.Name, () => measuredUnit.Value = unit.Name));
            }

            seamChoices.Add(new SpriteChoice("Intact — seams block the way", () => pipeSeamsAsPlains.Value = false));
            seamChoices.Add(new SpriteChoice("Broken — route costed as open", () => pipeSeamsAsPlains.Value = true));

            foreach (var option in Enum.GetValues<ReinforcementReachTransports>())
                transportChoices.Add(new TextChoice(transportLabel(option), transportTooltip(option), () => transports.Value = option));

            measuredUnit.BindValueChanged(_ => updateUnitSelection(), true);
            pipeSeamsAsPlains.BindValueChanged(_ => updateSeamSelection(), true);
            transports.BindValueChanged(_ => updateTransportSelection(), true);

            mapSkin?.BindValueChanged(_ => updateSeamTextures());
            buildingSkin?.BindValueChanged(_ => updateSeamTextures());

            updateSeamTextures();
            SetUnitPath(default_unit_path);

            //Alpha rather than a flag, so the player list's own auto size animates the panel in and out
            //instead of the column jumping.
            showOverlay.BindValueChanged(x => this.FadeTo(x.NewValue ? 1 : 0, 150, Easing.OutQuint), true);
            FinishTransforms();
        }

        private const string default_unit_path = "Units/OrangeStar";

        private static string transportLabel(ReinforcementReachTransports option)
        {
            switch (option)
            {
                case ReinforcementReachTransports.None:
                    return "None";

                case ReinforcementReachTransports.NavalOnly:
                    return "Naval";

                default:
                    return "All";
            }
        }

        private static string transportTooltip(ReinforcementReachTransports option)
        {
            switch (option)
            {
                case ReinforcementReachTransports.None:
                    return "Units walk the whole way";

                case ReinforcementReachTransports.NavalOnly:
                    return "Landers and black boats already on the map can ferry";

                default:
                    return "Any transport already on the map can carry, APCs and T-Copters included";
            }
        }

        private void updateUnitSelection()
        {
            var index = Array.IndexOf(GameMap.MEASURABLE_UNITS, measuredUnit.Value);
            setSelected(unitChoices, index);
        }

        private void updateSeamSelection() => setSelected(seamChoices, pipeSeamsAsPlains.Value ? 1 : 0);

        private void updateTransportSelection() => setSelected(transportChoices, (int)transports.Value);

        private static void setSelected<T>(FillFlowContainer<T> row, int index) where T : Drawable, IChoice
        {
            var i = 0;

            foreach (var choice in row)
                choice.SetSelected(i++ == index);
        }

        /// <summary>
        /// Sets which country's sprites the unit buttons are drawn with. The overlay measures every
        /// player at once, so this is only a matter of the icons not looking out of place next to the
        /// player list.
        /// </summary>
        public void SetUnitPath(string unitPath)
        {
            var i = 0;

            foreach (var choice in unitChoices)
            {
                if (i < GameMap.MEASURABLE_UNITS.Length)
                    choice.SetTexture($"{unitPath}/{GameMap.MEASURABLE_UNITS[i]}-0", $"{default_unit_path}/{GameMap.MEASURABLE_UNITS[i]}-0");

                i++;
            }
        }

        private void updateSeamTextures()
        {
            //Drawn from the same folders the map itself uses, so the two little pictures match the
            //tiles they stand for. Seams are buildings and rubble is terrain, hence the two skins.
            var building = (buildingSkin?.Value ?? BuildingSkin.AW2).ToString();
            var terrain = (mapSkin?.Value ?? MapSkin.Classic).ToFolder(buildingSkin?.Value ?? BuildingSkin.AW2);

            var i = 0;

            foreach (var choice in seamChoices)
            {
                if (i == 0)
                    choice.SetTexture($"Map/{building}/Neutral/HSeam-0", "Map/AW2/Neutral/HSeam-0");
                else
                    choice.SetTexture($"Map/{terrain}/Neutral/HRubble-0", "Map/Classic/Neutral/HRubble-0");

                i++;
            }
        }

        private interface IChoice
        {
            void SetSelected(bool value);
        }

        /// <summary>
        /// A small picture that can be picked. Used for both rows: a unit to measure, and whether a
        /// pipe seam is costed intact or broken.
        /// </summary>
        public partial class SpriteChoice : Container, IHasTooltip, IChoice
        {
            private readonly Sprite sprite;
            private readonly Box background;
            private readonly Action onClick;

            private bool selected;

            [Resolved]
            private NearestNeighbourTextureStore textureStore { get; set; }

            public LocalisableString TooltipText { get; }

            public SpriteChoice(string tooltip, Action onClick)
            {
                TooltipText = tooltip;
                this.onClick = onClick;

                Size = new Vector2(30);
                Masking = true;
                CornerRadius = 3;

                Children = new Drawable[]
                {
                    background = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = Color4.White,
                        Alpha = 0
                    },
                    sprite = new Sprite
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        Size = new Vector2(24),
                        Alpha = 0.45f
                    }
                };
            }

            public void SetTexture(string path, string fallback)
            {
                if (textureStore == null)
                    return;

                var texture = textureStore.Get(path) ?? textureStore.Get(fallback);

                if (texture != null)
                    sprite.Texture = texture;
            }

            public void SetSelected(bool value)
            {
                selected = value;

                background.FadeTo(value ? 0.3f : 0, 150, Easing.OutQuint);
                sprite.FadeTo(value ? 1 : 0.45f, 150, Easing.OutQuint);
            }

            protected override bool OnClick(ClickEvent e)
            {
                onClick?.Invoke();
                return true;
            }

            protected override bool OnHover(HoverEvent e)
            {
                if (!selected)
                    background.FadeTo(0.15f, 100, Easing.OutQuint);

                return base.OnHover(e);
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                background.FadeTo(selected ? 0.3f : 0, 150, Easing.OutQuint);
                base.OnHoverLost(e);
            }
        }

        /// <summary>
        /// A small word that can be picked, for the choices that have no picture worth drawing.
        /// </summary>
        public partial class TextChoice : Container, IHasTooltip, IChoice
        {
            private readonly SpriteText label;
            private readonly Box background;
            private readonly Action onClick;

            private bool selected;

            public LocalisableString TooltipText { get; }

            public TextChoice(string text, string tooltip, Action onClick)
            {
                TooltipText = tooltip;
                this.onClick = onClick;

                AutoSizeAxes = Axes.X;
                Height = 18;
                Masking = true;
                CornerRadius = 3;

                Children = new Drawable[]
                {
                    background = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = Color4.White,
                        Alpha = 0
                    },
                    label = new SpriteText
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        Margin = new MarginPadding { Horizontal = 7 },
                        Font = FontUsage.Default.With(size: 12),
                        Colour = Color4.White,
                        Alpha = 0.45f,
                        Text = text
                    }
                };
            }

            public void SetSelected(bool value)
            {
                selected = value;

                background.FadeTo(value ? 0.3f : 0, 150, Easing.OutQuint);
                label.FadeTo(value ? 1 : 0.45f, 150, Easing.OutQuint);
            }

            protected override bool OnClick(ClickEvent e)
            {
                onClick?.Invoke();
                return true;
            }

            protected override bool OnHover(HoverEvent e)
            {
                if (!selected)
                    background.FadeTo(0.15f, 100, Easing.OutQuint);

                return base.OnHover(e);
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                background.FadeTo(selected ? 0.3f : 0, 150, Easing.OutQuint);
                base.OnHoverLost(e);
            }
        }
    }
}
