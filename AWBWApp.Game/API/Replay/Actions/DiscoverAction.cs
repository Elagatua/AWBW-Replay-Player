using System;
using System.Collections.Generic;
using AWBWApp.Game.Game.Building;
using Newtonsoft.Json.Linq;
using osu.Framework.Graphics.Primitives;

namespace AWBWApp.Game.API.Replay.Actions
{
    public class DiscoveryCollection
    {
        public Dictionary<string, Discovery> DiscoveryByID = new Dictionary<string, Discovery>();

        public Dictionary<Vector2I, Dictionary<string, BuildingTile>> OriginalDiscovery = new Dictionary<Vector2I, Dictionary<string, BuildingTile>>();

        public DiscoveryCollection(JToken discoveryCollection)
        {
            if (isNothingDiscovered(discoveryCollection))
                return;

            foreach (var discoveryEntry in (JObject)discoveryCollection)
            {
                if (isNothingDiscovered(discoveryEntry.Value))
                    continue;

                var discovery = new Discovery();

                var discoveryObj = (JObject)discoveryEntry.Value;

                if (discoveryObj.TryGetValue("buildings", out var buildingToken))
                {
                    foreach (var buildingEntry in (JArray)buildingToken)
                    {
                        var building = ReplayActionHelper.ParseJObjectIntoReplayBuilding((JObject)buildingEntry);
                        discovery.DiscoveredBuildings.Add(building.Position, building);
                    }

                    if (!discovery.IsEmpty())
                        DiscoveryByID.Add(discoveryEntry.Key, discovery);
                }
            }
        }

        /// <summary>
        /// Whether a discovery payload says that nothing was discovered.
        /// </summary>
        /// <remarks>
        /// PHP's json_encode writes an empty associative array as <c>[]</c>, not <c>{}</c>, so a
        /// discovery holding nothing reaches us as an empty array rather than an empty object.
        /// This applies to the collection itself and to each player's entry within it: a move that
        /// reveals nothing to the acting player sends <c>{"4239089":[]}</c>.
        /// A <i>populated</i> array is a shape this parser has never seen and does not understand,
        /// so it still throws rather than being quietly dropped.
        /// </remarks>
        private static bool isNothingDiscovered(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null)
                return true;

            if (token.Type != JTokenType.Array)
                return false;

            if (((JArray)token).Count <= 0)
                return true;

            throw new Exception("Non-Empty Array for Discovery.");
        }

        public bool IsEmpty() => DiscoveryByID.Count <= 0;
    }

    public class Discovery
    {
        public Dictionary<Vector2I, ReplayBuilding> DiscoveredBuildings = new Dictionary<Vector2I, ReplayBuilding>();

        public bool IsEmpty() => DiscoveredBuildings.Count <= 0;
    }
}
