using System;
using System.Collections.Generic;
using AWBWApp.Game.Game.Logic;
using AWBWApp.Game.Game.Tile;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Shapes;
using osuTK.Graphics;

namespace AWBWApp.Game.UI
{
    /// <summary>
    /// Draws the reinforcement reach field: each tile tinted in the colour of whichever player could
    /// land a freshly built unit on it soonest.
    /// </summary>
    /// <remarks>
    /// Built the same way as <see cref="FogOfWarDrawable"/> — one drawable per tile, bound once to the
    /// generator's field — because the same thing is true of both: the field is replaced wholesale and
    /// often, and nothing about it needs to animate per tile beyond a fade.
    /// </remarks>
    public partial class ReinforcementReachDrawable : Container<ReinforcementReachDrawable.ReachTile>
    {
        private ReachTile[,] tiles;
        private IReadOnlyDictionary<long, Color4> playerColours;
        private ReinforcementReachGenerator generator;

        public ReinforcementReachDrawable()
        {
            AutoSizeAxes = Axes.Both;
            Alpha = 0;
        }

        public void NewStart(GameMap map, ReinforcementReachGenerator newGenerator, IReadOnlyDictionary<long, Color4> colours)
        {
            Clear();

            generator = newGenerator;
            playerColours = colours;
            tiles = new ReachTile[map.MapSize.X, map.MapSize.Y];

            for (int x = 0; x < map.MapSize.X; x++)
            {
                for (int y = 0; y < map.MapSize.Y; y++)
                {
                    tiles[x, y] = new ReachTile
                    {
                        Position = GameMap.GetDrawablePositionForBottomOfTile(new Vector2I(x, y))
                    };
                    Add(tiles[x, y]);
                }
            }

            generator.Reach.BindValueChanged(x => applyField(x.NewValue), true);
        }

        /// <summary>
        /// Swaps the colour each player is drawn in, for when someone changes a player's country from
        /// the player list. The field is keyed by player rather than by country, so nothing has to be
        /// recomputed — the same tiles are simply repainted.
        /// </summary>
        public void SetPlayerColours(IReadOnlyDictionary<long, Color4> colours)
        {
            playerColours = colours;
            applyField(generator?.Reach.Value);
        }

        private void applyField(ReinforcementReachTile[,] field)
        {
            if (tiles == null || field == null)
                return;

            var xLength = Math.Min(tiles.GetLength(0), field.GetLength(0));
            var yLength = Math.Min(tiles.GetLength(1), field.GetLength(1));

            for (int x = 0; x < xLength; x++)
            {
                for (int y = 0; y < yLength; y++)
                {
                    var reach = field[x, y];

                    if (!reach.OwnerID.HasValue || playerColours == null || !playerColours.TryGetValue(reach.OwnerID.Value, out var colour))
                    {
                        tiles[x, y].SetUnowned();
                        continue;
                    }

                    tiles[x, y].SetOwned(colour, reach.Margin);
                }
            }
        }

        public partial class ReachTile : Container
        {
            /// <summary>
            /// A tile nobody else can reach within this much of the owner's own arrival is drawn at full
            /// strength; one they arrive at the same moment is drawn at <see cref="min_alpha"/>.
            /// </summary>
            private const float safe_margin = 2f;

            private const float min_alpha = 0.14f;
            private const float max_alpha = 0.45f;

            /// <summary>
            /// Margin at or below which a tile is a seam between two players and gets an outline.
            /// </summary>
            private const float seam_margin = 0.5f;

            private readonly Box tint;

            public ReachTile()
            {
                Size = DrawableTile.BASE_SIZE;
                Masking = true;
                BorderColour = Color4.White;
                BorderThickness = 0;

                Child = tint = new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Alpha = 0
                };
            }

            public void SetUnowned()
            {
                tint.FadeOut(150, Easing.InQuint);
                BorderThickness = 0;
            }

            public void SetOwned(Color4 colour, float margin)
            {
                var clamped = float.IsPositiveInfinity(margin) ? safe_margin : Math.Clamp(margin, 0, safe_margin);
                var alpha = min_alpha + (max_alpha - min_alpha) * (clamped / safe_margin);

                tint.Colour = colour;
                tint.FadeTo(alpha, 150, Easing.OutQuint);

                //The seam is where the two players arrive at nearly the same time. It is the one part of
                //the field worth outlining, because it is the only part either side can still argue over.
                BorderThickness = clamped <= seam_margin ? 1 : 0;
            }
        }
    }
}
