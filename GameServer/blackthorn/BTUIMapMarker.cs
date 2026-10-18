using DOL.GS;
using System;
using Newtonsoft.Json;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    [JsonConverter(typeof(BTUIMapMarkerJsonConverter))]
    public class BTUIMapMarker
    {
        public string id
        {
            get;
            set;
        }
        public string name
        {
            get;
            set;
        }

        public string type
        {
            get;
            set;
        }

        public int x {
            get;
            set;
        }
        public int y
        {
            get;
            set;
        }
        public int z
        {
            get;
            set;
        }
        public ushort heading
        {
            get;
            set;
        }
        public ushort? zoneId
        {
            get;
            set;
        }
        public string objectId
        {
            get;
            set;
        }
        public object metadata
        {
            get;
            set;
        }
        public int questId
        {
            get;
            set;
        }
        public int questStepId
        {
            get;
            set;
        }

        public BTUIMapMarker Clone()
        {
            return new BTUIMapMarker
            {
                id = id,
                name = name,
                type = type,
                x = x,
                y = y,
                z = z,
                heading = heading,
                zoneId = zoneId,
                objectId = objectId,
                metadata = metadata,
                questId = questId,
                questStepId = questStepId
            };
        }

        public BTUIMapMarker CloneWithMetadata(object markerMetadata)
        {
            BTUIMapMarker clone = Clone();
            clone.metadata = markerMetadata;
            return clone;
        }
    }

    /// <summary>
    /// A compact, shareable position used by quest heatmaps. The full marker payload is
    /// materialized only when a quest is sent to a launcher client.
    /// </summary>
    public readonly struct BTUIQuestMapPoint
    {
        public BTUIQuestMapPoint(int x, int y, int z, ushort zoneId, string objectId)
        {
            X = x;
            Y = y;
            Z = z;
            ZoneId = zoneId;
            ObjectId = objectId;
        }

        public int X { get; }
        public int Y { get; }
        public int Z { get; }
        public ushort ZoneId { get; }
        public string ObjectId { get; }
    }

    /// <summary>
    /// Stores the fields shared by every marker in a quest goal once, plus compact point
    /// arrays. It retains the existing IReadOnlyList contract for callers and wire output.
    /// </summary>
    public sealed class BTUIQuestMapMarkerCollection : IReadOnlyList<BTUIMapMarker>
    {
        private readonly List<Group> _groups = new();
        private int _count;

        public int Count => _count;

        public BTUIMapMarker this[int index]
        {
            get
            {
                if ((uint)index >= (uint)_count)
                    throw new ArgumentOutOfRangeException(nameof(index));

                foreach (Group group in _groups)
                {
                    if (index < group.Points.Length)
                        return CreateMarker(group.Template, group.Points[index]);

                    index -= group.Points.Length;
                }

                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        public void Add(BTUIMapMarker template, BTUIQuestMapPoint[] points)
        {
            if (template == null)
                throw new ArgumentNullException(nameof(template));
            if (points == null)
                throw new ArgumentNullException(nameof(points));
            if (points.Length == 0)
                return;

            _groups.Add(new Group(template, points));
            _count += points.Length;
        }

        public IEnumerator<BTUIMapMarker> GetEnumerator()
        {
            foreach (Group group in _groups)
            {
                foreach (BTUIQuestMapPoint point in group.Points)
                    yield return CreateMarker(group.Template, point);
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private static BTUIMapMarker CreateMarker(BTUIMapMarker template, BTUIQuestMapPoint point)
        {
            return new BTUIMapMarker
            {
                id = template.id,
                name = template.name,
                type = template.type,
                x = point.X,
                y = point.Y,
                z = point.Z,
                heading = template.heading,
                zoneId = point.ZoneId,
                objectId = point.ObjectId,
                metadata = template.metadata,
                questId = template.questId,
                questStepId = template.questStepId
            };
        }

        private sealed class Group
        {
            public Group(BTUIMapMarker template, BTUIQuestMapPoint[] points)
            {
                Template = template;
                Points = points;
            }

            public BTUIMapMarker Template { get; }
            public BTUIQuestMapPoint[] Points { get; }
        }
    }

    public sealed class BTUIMapMarkerJsonConverter : JsonConverter
    {
        public override bool CanRead => false;

        public override bool CanConvert(Type objectType)
        {
            return objectType == typeof(BTUIMapMarker);
        }

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            if (value == null)
            {
                writer.WriteNull();
                return;
            }

            BTUIMapMarker marker = (BTUIMapMarker)value;

            writer.WriteStartObject();
            WriteString(writer, nameof(BTUIMapMarker.id), marker.id);
            WriteString(writer, nameof(BTUIMapMarker.name), marker.name);
            WriteString(writer, nameof(BTUIMapMarker.type), marker.type);
            WriteInt(writer, nameof(BTUIMapMarker.x), marker.x);
            WriteInt(writer, nameof(BTUIMapMarker.y), marker.y);
            WriteInt(writer, nameof(BTUIMapMarker.z), marker.z);
            WriteInt(writer, nameof(BTUIMapMarker.heading), marker.heading);
            writer.WritePropertyName(nameof(BTUIMapMarker.zoneId));
            if (marker.zoneId.HasValue)
            {
                writer.WriteValue((int)marker.zoneId.Value);
            }
            else
            {
                writer.WriteNull();
            }
            WriteString(writer, nameof(BTUIMapMarker.objectId), marker.objectId);
            writer.WritePropertyName(nameof(BTUIMapMarker.metadata));
            serializer.Serialize(writer, marker.metadata);
            WriteInt(writer, nameof(BTUIMapMarker.questId), marker.questId);
            WriteInt(writer, nameof(BTUIMapMarker.questStepId), marker.questStepId);
            writer.WriteEndObject();
        }

        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            throw new NotSupportedException($"{nameof(BTUIMapMarkerJsonConverter)} is only used for writing.");
        }

        private static void WriteString(JsonWriter writer, string name, string value)
        {
            writer.WritePropertyName(name);
            writer.WriteValue(value);
        }

        private static void WriteInt(JsonWriter writer, string name, int value)
        {
            writer.WritePropertyName(name);
            writer.WriteValue(value);
        }
    }

    public enum EMapMarkerType : int
    {
        [StringValue("None")]
        None = 0,

        [StringValue("Boss")]
        Boss = 1,

        [StringValue("QuestAccept")]
        QuestAccept = 2,

        [StringValue("QuestFinish")]
        QuestFinish = 3,
        [StringValue("MainPlayer")]
        MainPlayer = 4,

        [StringValue("GroupMember")]
        GroupMember = 26,

        [StringValue("QuestCurrent")]
        QuestCurrent = 5,

        [StringValue("QuestStepGoal")]
        QuestStepGoal = 6,

        [StringValue("Town")]
        Town = 7,

        [StringValue("Keep")]
        Keep = 8,

        [StringValue("Dungeon")]
        Dungeon = 9,


        [StringValue("Dot")]
        Dot = 10,
        /// <summary>A living objective monster in the player's time trial (a red dot).</summary>
        [StringValue("TrialMob")]
        TrialMob = 40,


        [StringValue("PortCamp")]
        PortCamp = 11,

        [StringValue("EchoCamp")]
        EchoCamp = 12,

        [StringValue("ClassTrainer")]
        ClassTrainer = 13,

        [StringValue("PoisonMerchant")]
        PoisonMerchant = 14,

        [StringValue("PotionMerchant")]
        PotionMerchant = 25,

        [StringValue("ArrowMerchant")]
        ArrowMerchant = 15,

        [StringValue("Gravestone")]
        Gravestone = 16,

        [StringValue("DyeMerchant")]
        DyeMerchant = 17,

        [StringValue("Healer")]
        Healer = 18,

        [StringValue("BindStone")]
        BindStone = 19,

        [StringValue("Recharger")]
        Recharger = 20,

        [StringValue("EmptyLot")]
        EmptyLot = 21,

        [StringValue("SupplyCamp")]
        SupplyCamp = 22,

        [StringValue("ScoutCamp")]
        ScoutCamp = 23,

        [StringValue("MapPing")]
        MapPing = 24,

        [StringValue("EnemyMark")]
        EnemyMark = 27,
    }
}
