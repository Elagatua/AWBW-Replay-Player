using AWBWApp.Game.API.Replay.Actions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace AWBWApp.Game.Tests.Replays
{
    /// <summary>
    /// Covers the two encodings AWBW uses for an empty `discovered` payload.
    /// </summary>
    /// <remarks>
    /// The payload is an associative array on the server, and PHP's json_encode writes an empty
    /// associative array as `[]` rather than `{}`. Both the collection and each player's entry
    /// inside it can therefore arrive as an empty array, and both mean "nothing was discovered".
    /// </remarks>
    [TestFixture]
    public class TestDiscoveryParsing
    {
        /// <summary>
        /// The shape taken from game 1770253 day 15, where a Tank moves one tile and reveals
        /// nothing: the collection is an object, but the acting player's entry is an empty array.
        /// </summary>
        [Test]
        public void TestAPlayerEntryOfAnEmptyArrayIsNothingDiscovered()
        {
            var collection = parse("{\"4239089\":[]}");

            Assert.That(collection.IsEmpty(), Is.True);
        }

        [Test]
        public void TestACollectionOfAnEmptyArrayIsNothingDiscovered()
        {
            Assert.That(parse("[]").IsEmpty(), Is.True);
        }

        [Test]
        public void TestANullPlayerEntryIsNothingDiscovered()
        {
            Assert.That(parse("{\"4239089\":null}").IsEmpty(), Is.True);
        }

        /// <summary>
        /// An empty entry alongside a populated one must not cost the populated one.
        /// </summary>
        [Test]
        public void TestAnEmptyEntryDoesNotHideTheOtherPlayersDiscoveries()
        {
            var collection = parse("{\"4239089\":[],\"4240194\":" + buildings + "}");

            Assert.That(collection.IsEmpty(), Is.False);
            Assert.That(collection.DiscoveryByID.Keys, Is.EquivalentTo(new[] { "4240194" }));
            Assert.That(collection.DiscoveryByID["4240194"].DiscoveredBuildings, Has.Count.EqualTo(1));
        }

        /// <summary>
        /// An empty array is a representation of emptiness; a populated one is a shape this parser
        /// has never seen. Accepting the first must not quietly accept the second.
        /// </summary>
        [Test]
        public void TestAPopulatedArrayStillThrows()
        {
            Assert.That(() => parse("[" + buildings + "]"), Throws.Exception);
            Assert.That(() => parse("{\"4239089\":[" + buildings + "]}"), Throws.Exception);
        }

        //Taken verbatim from a `discovered` payload in game 1770253.
        private const string buildings = "{\"buildings\":[{\"buildings_id\":91755865,\"buildings_x\":1,\"buildings_y\":13,\"buildings_capture\":20,\"terrain_id\":35,\"terrain_name\":\"Neutral Base\",\"terrain_defense\":3,\"is_occupied\":false,\"buildings_players_id\":null,\"buildings_team\":null}]}";

        private static DiscoveryCollection parse(string json) => new DiscoveryCollection(JToken.Parse(json));
    }
}
