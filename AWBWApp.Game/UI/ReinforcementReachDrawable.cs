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

        /// <summary>
        /// Who a tile is drawn as belonging to, which is not quite who the field says owns it.
        /// </summary>
        /// <remarks>
        /// Contested ground reads as nobody's, so that it is left bare and the frontline is drawn
        /// around it rather than through it. The field still knows who is marginally ahead there; it
        /// is simply not worth saying, since the whole point of that band is that neither side holds
        /// it yet.
        /// </remarks>
        private static long? shownOwner(ReinforcementReachTile tile)
        {
            if (!tile.OwnerID.HasValue)
                return null;

            return ReinforcementReachGenerator.IsNeutralMargin(tile.Margin) ? null : tile.OwnerID;
        }

        private static readonly (int X, int Y)[] neighbour_offsets = { (0, -1), (0, 1), (-1, 0), (1, 0) };

        /// <summary>
        /// Hands any pocket of ownerless ground that only one player borders to that player.
        /// </summary>
        /// <remarks>
        /// Nobody owns a tile the reference unit cannot stand on, so a pipe, a mountain range or a
        /// lake inside a player's territory comes out of the search as a hole. Left alone, each hole
        /// is a boundary on every side, and its neighbours draw a complete white box around it — a
        /// scatter of little frames well behind the lines, pointing at ground neither player was ever
        /// going to fight over.
        /// <para>
        /// A pocket that only one player borders is not a boundary at all; there is nobody on the
        /// other side of it. Giving it to that player closes the hole, and the frontline is left
        /// marking only the places where two players actually meet. A pocket that borders two takes
        /// its chances and stays bare, because that one is genuinely between them.
        /// </para>
        /// <para>
        /// Off the edge of the map counts for nothing either way, so a bay in the corner of one
        /// player's ground is absorbed just as an inland lake is.
        /// </para>
        /// </remarks>
        private static void absorbPockets(long?[,] owners, float[,] distances, int xLength, int yLength)
        {
            var visited = new bool[xLength, yLength];
            var pocket = new List<Vector2I>();
            var pending = new Stack<Vector2I>();

            for (int x = 0; x < xLength; x++)
            {
                for (int y = 0; y < yLength; y++)
                {
                    if (visited[x, y] || owners[x, y].HasValue)
                        continue;

                    pocket.Clear();
                    pending.Clear();
                    pending.Push(new Vector2I(x, y));
                    visited[x, y] = true;

                    long? borderedBy = null;
                    var borderedByMoreThanOne = false;

                    //The pocket takes the strength of the nearest thing to a front around it, so that
                    //a lake behind the lines reads as settled and one wedged against the fighting does
                    //not suddenly read as safe ground.
                    var distance = float.PositiveInfinity;

                    while (pending.Count > 0)
                    {
                        var at = pending.Pop();
                        pocket.Add(at);

                        foreach (var offset in neighbour_offsets)
                        {
                            var nx = at.X + offset.X;
                            var ny = at.Y + offset.Y;

                            if (nx < 0 || ny < 0 || nx >= xLength || ny >= yLength)
                                continue;

                            var owner = owners[nx, ny];

                            if (!owner.HasValue)
                            {
                                if (visited[nx, ny])
                                    continue;

                                visited[nx, ny] = true;
                                pending.Push(new Vector2I(nx, ny));
                                continue;
                            }

                            if (borderedBy.HasValue && borderedBy != owner)
                                borderedByMoreThanOne = true;

                            borderedBy = owner;
                            distance = MathF.Min(distance, distances[nx, ny]);
                        }
                    }

                    if (borderedByMoreThanOne || !borderedBy.HasValue)
                        continue;

                    foreach (var tile in pocket)
                    {
                        owners[tile.X, tile.Y] = borderedBy;
                        distances[tile.X, tile.Y] = distance;
                    }
                }
            }
        }

        private void applyField(ReinforcementReachTile[,] field)
        {
            if (tiles == null || field == null)
                return;

            var xLength = Math.Min(tiles.GetLength(0), field.GetLength(0));
            var yLength = Math.Min(tiles.GetLength(1), field.GetLength(1));

            //Worked out up front for the whole field, because a tile's frontline depends on its
            //neighbours and reading those back off the drawables would be a lie — they are mid fade
            //from whatever the field said last time.
            var owners = new long?[xLength, yLength];
            var distances = new float[xLength, yLength];

            for (int x = 0; x < xLength; x++)
            {
                for (int y = 0; y < yLength; y++)
                {
                    owners[x, y] = shownOwner(field[x, y]);
                    distances[x, y] = field[x, y].NeutralDistance;
                }
            }

            absorbPockets(owners, distances, xLength, yLength);

            //Off the edge of the field counts as the same owner, so the map's own border is never
            //mistaken for a front. A front is somewhere a player could lose ground across.
            bool isFront(int x, int y, int dx, int dy)
            {
                var nx = x + dx;
                var ny = y + dy;

                if (nx < 0 || ny < 0 || nx >= xLength || ny >= yLength)
                    return false;

                return owners[nx, ny] != owners[x, y];
            }

            for (int x = 0; x < xLength; x++)
            {
                for (int y = 0; y < yLength; y++)
                {
                    var owner = owners[x, y];

                    if (!owner.HasValue || playerColours == null || !playerColours.TryGetValue(owner.Value, out var colour))
                    {
                        tiles[x, y].SetUnowned();
                        continue;
                    }

                    var edges = Edges.None;

                    //Y grows downward in drawable space, so -1 is the tile drawn above this one.
                    if (isFront(x, y, 0, -1))
                        edges |= Edges.Top;
                    if (isFront(x, y, 0, 1))
                        edges |= Edges.Bottom;
                    if (isFront(x, y, -1, 0))
                        edges |= Edges.Left;
                    if (isFront(x, y, 1, 0))
                        edges |= Edges.Right;

                    tiles[x, y].SetOwned(colour, distances[x, y], edges);
                }
            }
        }

        /// <summary>
        /// Which sides of a tile the frontline runs along.
        /// </summary>
        [Flags]
        public enum Edges
        {
            None = 0,
            Top = 1,
            Right = 2,
            Bottom = 4,
            Left = 8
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
            /// What the ground nearest the front is drawn at. It is a floor rather than a vanishing
            /// point: that is the part of the map being read, so it has to be plainly visible over the
            /// terrain, not merely present.
            /// </summary>
            private const float min_alpha = 0.3f;

            /// <summary>
            /// What settled territory is drawn at. High enough to read as solid colour rather than as a
            /// wash over the terrain, which is the point: by the time a tile is this far back, what is
            /// under it matters less than whose it is.
            /// </summary>
            private const float max_alpha = 0.75f;

            /// <summary>
            /// How much of a flat neutral is laid over the terrain before anything is tinted.
            /// </summary>
            /// <remarks>
            /// The terrain is not a blank page. It is green, blue and brown, and a translucent tint over
            /// it comes out as a mixture of the two — a blue wash reads teal over grass and slate over
            /// road. Measured across the game's own tiles, a faction's hue swings by about 60 degrees
            /// depending on what it lands on, which is what makes two players hard to tell apart even
            /// when each is plainly visible on its own.
            /// <para>
            /// Washing the terrain toward neutral first cuts that swing to roughly 40 degrees. It is the
            /// one thing that helps every faction at once, because it works on the half of the problem
            /// that is not the palette's fault — no choice of colours can stop green grass tinting a
            /// blue that is laid over it.
            /// </para>
            /// <para>
            /// It is a compromise in one respect: a flat grey pulls fogged ground up as well as clear
            /// ground down, so fog is a little less obvious while the overlay is showing. Fog stays
            /// legible, and the overlay is something switched on to read one particular question.
            /// </para>
            /// </remarks>
            private const float scrim_alpha = 0.35f;

            /// <summary>
            /// How thick the frontline is drawn, in pixels.
            /// </summary>
            private const float frontline_thickness = 2f;

            private readonly Box tint;
            private readonly Box top;
            private readonly Box right;
            private readonly Box bottom;
            private readonly Box left;

            public ReachTile()
            {
                Size = DrawableTile.BASE_SIZE;
                Masking = true;

                InternalChildren = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = Color4.Gray,
                        Alpha = scrim_alpha
                    },
                    tint = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Alpha = 0
                    },
                    top = frontlineEdge(Anchor.TopLeft, Axes.X),
                    bottom = frontlineEdge(Anchor.BottomLeft, Axes.X),
                    left = frontlineEdge(Anchor.TopLeft, Axes.Y),
                    right = frontlineEdge(Anchor.TopRight, Axes.Y)
                };
            }

            private static Box frontlineEdge(Anchor anchor, Axes along) => new Box
            {
                Anchor = anchor,
                Origin = anchor,
                RelativeSizeAxes = along,
                Height = along == Axes.X ? frontline_thickness : 1,
                Width = along == Axes.Y ? frontline_thickness : 1,
                Alpha = 0
            };

            public void SetUnowned()
            {
                tint.FadeOut(150, Easing.InQuint);

                //Deliberately without a colour. An edge on its way out keeps whatever it was last
                //drawn in: there is no colour that is right for a line nobody owns any more, and
                //painting one shows a frame of it before the fade has taken the line away.
                setEdges(null, Edges.None);
            }

            /// <summary>
            /// Strength is distance back from the front, counted in whole moves of the unit being
            /// measured. The ground nearest the front is the most transparent thing on the map and
            /// territory thickens behind it.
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
            public void SetOwned(Color4 colour, float neutralDistance, Edges edges)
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
                setEdges(colour, edges);
            }

            /// <summary>
            /// The frontline is drawn only on the sides where this tile's owner gives way to somebody
            /// else or to contested ground.
            /// </summary>
            /// <remarks>
            /// Outlining each contested tile on all four sides, which is what this did before, draws a
            /// box around every tile of a band several tiles wide — so a front reads as a field of loose
            /// squares rather than as a line. Drawing only the sides that are genuinely a boundary
            /// leaves one continuous contour per player, with the contested ground bare between them,
            /// and shows the width of the no man's land as a side effect.
            /// <para>
            /// It is drawn in the owner's own colour rather than in white, because the line belongs to
            /// one player and not to the gap. Each side of a no man's land gets its own contour, so
            /// which way a stretch of frontline faces can be read off the line itself; a single white
            /// edging made the two sides look like one shared wall. The colour is laid down opaque,
            /// which also makes it visible against ground the tint is still faint over.
            /// </para>
            /// </remarks>
            private void setEdges(Color4? colour, Edges edges)
            {
                setEdge(top, colour, edges.HasFlag(Edges.Top));
                setEdge(right, colour, edges.HasFlag(Edges.Right));
                setEdge(bottom, colour, edges.HasFlag(Edges.Bottom));
                setEdge(left, colour, edges.HasFlag(Edges.Left));
            }

            /// <summary>
            /// Only a line that is going to be seen is ever repainted.
            /// </summary>
            /// <remarks>
            /// Colour is instant and alpha is not, so painting a line that is on its way out shows the
            /// new colour for the length of the fade. That is what made switching the measured unit
            /// flash white: the front moves, the tiles the old line ran along become contested, and
            /// every one of them was being repainted on the way out.
            /// <para>
            /// A line that is already up changes colour by fading, since a snap reads as a flicker.
            /// One that is still invisible takes the new colour outright, because fading it would mean
            /// fading up through whatever it happened to be the last time it was drawn.
            /// </para>
            /// </remarks>
            private static void setEdge(Box edge, Color4? colour, bool shown)
            {
                if (shown && colour.HasValue)
                {
                    if (edge.Alpha > 0)
                        edge.FadeColour(colour.Value, 150, Easing.OutQuint);
                    else
                        edge.Colour = colour.Value;
                }

                edge.FadeTo(shown ? 1 : 0, 150, Easing.OutQuint);
            }
        }
    }
}
