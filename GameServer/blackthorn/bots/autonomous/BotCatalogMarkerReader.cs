using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Blackthorn.GS;

namespace DOL.GS.Bots
{
    // Catalog decisions use giver locations. Objective navigation comes from the journal,
    // and XP/travel estimates use the world-owned template goals. Skip heatmaps before
    // constructing their per-spawn marker objects and strings, not after deserialization.
    internal sealed class BotCatalogMarkerReader : JsonConverter<List<BTUIMapMarker>>
    {
        public override List<BTUIMapMarker> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("Expected marker array");
            List<BTUIMapMarker> result = new();
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray) return result;
                if (reader.TokenType == JsonTokenType.Null) continue;
                if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException("Expected marker object");
                Utf8JsonReader probe = reader;
                bool giver = false;
                while (probe.Read() && probe.TokenType != JsonTokenType.EndObject)
                {
                    if (probe.TokenType != JsonTokenType.PropertyName) throw new JsonException("Expected marker property");
                    bool isType = IsTypeProperty(ref probe);
                    if (!probe.Read()) throw new JsonException("Incomplete marker property");
                    if (isType)
                    {
                        if (probe.TokenType is not (JsonTokenType.String or JsonTokenType.Null))
                            throw new JsonException("Invalid marker type");
                        giver = probe.TokenType == JsonTokenType.String && probe.ValueTextEquals("QuestAccept"u8);
                    }
                    if (!probe.TrySkip()) throw new JsonException("Incomplete marker property");
                }
                if (probe.TokenType != JsonTokenType.EndObject) throw new JsonException("Incomplete marker");
                if (giver) result.Add(JsonSerializer.Deserialize<BTUIMapMarker>(ref reader, options));
                else if (!reader.TrySkip()) throw new JsonException("Incomplete marker");
            }
            throw new JsonException("Incomplete marker array");
        }

        public override void Write(Utf8JsonWriter writer, List<BTUIMapMarker> value, JsonSerializerOptions options)
            => throw new NotSupportedException("Bot catalog options are read-only");

        private static bool IsTypeProperty(ref Utf8JsonReader reader)
        {
            if (reader.HasValueSequence || reader.ValueIsEscaped)
                return string.Equals(reader.GetString(), "type", StringComparison.OrdinalIgnoreCase);
            ReadOnlySpan<byte> name = reader.ValueSpan;
            return name.Length == 4 && (name[0] | 32) == 't' && (name[1] | 32) == 'y'
                && (name[2] | 32) == 'p' && (name[3] | 32) == 'e';
        }
    }
}
