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

                    tiles[x, y].SetOwned(colour, reach.Margin, reach.NeutralDistance);
                }
            }
        }

        public partial class ReachTile : Container
        {
            /// <summary>
            /// How much of the remaining distance to <see cref="max_alpha"/> survives each further move
            /// back from the front. At a half, the first move back closes half the gap, the second half
            /// of what is left, and so on.
            /// </summary>
            /// <remarks>
            /// Lower puts more of the contrast in the first move or two; higher spreads it further back.
            /// Because it converges rather than arriving, there is no distance at which the scale runs
            /// out — a cramped map and a sprawling one are both drawn on the same ruler.
            /// </remarks>
            private const float falloff_per_move = 0.5f;

            /// <summary>
            /// What the frontline itself is drawn at. It is a floor rather than a vanishing point: the
            /// contested ground is the part of the map being read, so it has to be plainly visible over
            /// the terrain, not merely present.
            /// </summary>
            private const float min_alpha = 0.3f;

            /// <summary>
            /// What settled territory is drawn at. High enough to read as solid colour rather than as a
            /// wash over the terrain, which is the point: by the time a tile is this far back, what is
            /// under it matters less than whose it is.
            /// </summary>
            private const float max_alpha = 0.75f;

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

            /// <summary>
            /// Strength is distance back from the front, counted in whole moves of the unit being
            /// measured. The frontline is the most transparent thing on the map and territory thickens
            /// behind it.
            /// </summary>
            /// <remarks>
            /// <para>
            /// Whole moves rather than a smooth ramp, because a move is the thing a player actually
            /// plans in: the bands say "this is two turns behind the line" at a glance, which a gradient
            /// of the same information does not. A tile with no front to measure from reads as settled,
            /// so a map nobody is contesting is drawn as one player's rather than as one long frontline.
            /// </para>
            /// <para>
            /// The bands close on full strength rather than climbing to it evenly, because the back of
            /// a player's territory is not what anyone is reading the overlay for. Spending the contrast
            /// evenly spends most of it separating two rear areas that are both simply safe, and leaves
            /// too little to tell the first move off the line from the second.
            /// </para>
            /// </remarks>
            public void SetOwned(Color4 colour, float margin, float neutralDistance)
            {
                float alpha;

                if (float.IsPositiveInfinity(neutralDistance))
                    alpha = max_alpha;
                else
                {
                    var moves = Math.Max(0, (int)neutralDistance);
                    alpha = max_alpha - (max_alpha - min_alpha) * MathF.Pow(falloff_per_move, moves);
                }

                tint.Colour = colour;
                tint.FadeTo(alpha, 150, Easing.OutQuint);

                //The seam is where the two players arrive at nearly the same time. It is the one part of
                //the field worth outlining, because it is the only part either side can still argue over.
                BorderThickness = margin <= ReinforcementReachGenerator.NEUTRAL_MARGIN ? 1 : 0;
            }
        }
    }
}
