using System.Collections.Generic;
using AWBWApp.Game.Game.COs;
using osu.Framework.Graphics.Primitives;

namespace AWBWApp.Game.Game.Logic
{
    /// <summary>
    /// One tile's reading in the reinforcement reach overlay.
    /// </summary>
    public struct ReinforcementReachTile
    {
        /// <summary>
        /// The player whose production reaches this tile soonest, or <c>null</c> when nobody's does.
        /// </summary>
        public long? OwnerID;

        /// <summary>
        /// Fractional turns for <see cref="OwnerID"/> to arrive — whole turns, plus the share of a
        /// turn's movement spent on the way in. A source building reads 0 and the far edge of the
        /// first turn's reach reads 1.
        /// </summary>
        public float Arrival;

        /// <summary>
        /// How much later the next soonest player arrives. 0 is a frontline tile, 2 or more means the
        /// owner gets a whole turn to react first, and infinity means nobody else can reach it at all.
        /// </summary>
        public float Margin;

        /// <summary>
        /// The whole turn <see cref="OwnerID"/> first has a unit standing here, and the whole turn the
        /// next soonest player does. <see cref="int.MaxValue"/> where there is no such player.
        /// </summary>
        /// <remarks>
        /// Kept alongside <see cref="Margin"/> rather than derived from it, because they answer
        /// different questions and only one of them is about what a player can do. A margin is a
        /// fraction of a turn; a turn is when a unit is actually there. Two players who both arrive on
        /// turn 3 are contesting the tile however much movement either had left over, so a tile whose
        /// two turns are equal is neutral ground no matter what the margin says. See
        /// <see cref="ReinforcementReachGenerator.IsContested"/>.
        /// </remarks>
        public int ArrivalTurn;

        /// <inheritdoc cref="ArrivalTurn"/>
        public int RunnerUpTurn;

        /// <summary>
        /// How many of the owner's own moves this tile is from the nearest neutral tile, fractionally.
        /// A neutral tile reads 0, one full move back from the front reads 1, and infinity means this
        /// tile cannot reach a frontline at all — which on a map with no contested ground is every
        /// tile.
        /// </summary>
        /// <remarks>
        /// This is what the overlay's strength is drawn from, so it is a measure of how near the front
        /// a tile is rather than of how safely it is held. <see cref="Margin"/> decides where the front
        /// <em>is</em>; this decides how far away from it you are standing.
        /// </remarks>
        public float NeutralDistance;
    }

    /// <summary>
    /// One player's production buildings for the unit being measured, along with what that unit's
    /// movement is worth under that player's CO.
    /// </summary>
    public class ReinforcementReachPlayer
    {
        public long PlayerID;

        /// <summary>
        /// The unit's movement range including any active power's increase. A player whose range comes
        /// out below 1 is skipped rather than searched.
        /// </summary>
        public int MovementRange;

        public COPower DayToDay;

        /// <summary>
        /// Positions of the buildings that can produce the unit being measured. Bases for ground,
        /// airports for air, ports for sea.
        /// </summary>
        public List<Vector2I> Sources = new List<Vector2I>();

        /// <summary>
        /// This player's transports already on the board that could carry the unit being measured.
        /// Empty unless the user has asked for them.
        /// </summary>
        public List<ReinforcementReachTransport> Transports = new List<ReinforcementReachTransport>();
    }

    /// <summary>
    /// One transport standing on the board, as a ferry the measured unit could use.
    /// </summary>
    public class ReinforcementReachTransport
    {
        public Vector2I Position;

        /// <summary>
        /// The transport's own movement, which is what confines a lander to the stretch of water it is
        /// already floating in.
        /// </summary>
        public MovementType MovementType;

        public int MovementRange;
    }

    /// <summary>
    /// Which transports already on the board the overlay is allowed to route through.
    /// </summary>
    public enum ReinforcementReachTransports
    {
        /// <summary>
        /// Units walk the whole way.
        /// </summary>
        None,

        /// <summary>
        /// Landers, black boats, cruisers and carriers — the ones that cross water a unit cannot.
        /// </summary>
        NavalOnly,

        /// <summary>
        /// Every transport, APCs and T-Copters included.
        /// </summary>
        All
    }
}
