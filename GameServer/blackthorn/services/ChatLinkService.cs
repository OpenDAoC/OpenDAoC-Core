using System;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Collections.Generic;
using DOL.Database;
using Newtonsoft.Json.Linq;

namespace DOL.GS
{
    // Link creation/resolution is cold API work. Native chat delivery never
    // queries a table or scans ItemTemplate. A token names one immutable snapshot.
    public static class ChatLinkService
    {
        private static readonly ConcurrentDictionary<string, string> Cache = new();
        private static readonly ConcurrentQueue<string> CacheOrder = new();
        private static readonly object[] CreateGates = BuildCreateGates();
        private static readonly ConcurrentDictionary<string, string> ContentTokens = new();
        private static readonly ConcurrentQueue<string> ContentOrder = new();
        private static object[] BuildCreateGates()
        {
            var gates = new object[64];
            for (int i = 0; i < gates.Length; i++) gates[i] = new object();
            return gates;
        }
        // Canonical property order makes equivalent public snapshots share a row.
        private static JToken Canonical(JToken value)
        {
            if (value is JObject obj)
            {
                var properties = new List<JProperty>(obj.Properties());
                properties.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
                var result = new JObject();
                foreach (var property in properties) result[property.Name] = Canonical(property.Value);
                return result;
            }
            if (value is JArray array)
            {
                var result = new JArray();
                foreach (var element in array) result.Add(Canonical(element));
                return result;
            }
            return value.DeepClone();
        }
        public static bool IsToken(string token)
        {
            if (token == null || token.Length != 24) return false;
            foreach (char c in token) if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) return false;
            return true;
        }
        public static string Label(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "Link";
            var text = new System.Text.StringBuilder(80);
            foreach (char c in value)
            {
                if (text.Length >= 80) break;
                if (c >= ' ' && c <= '~' && c != '[' && c != ']' && c != '|') text.Append(c);
            }
            return text.Length == 0 ? "Link" : text.ToString();
        }
        public static JObject Create(JObject payload)
        {
            payload = (JObject)payload.DeepClone();
            payload.Remove("id");
            payload.Remove("text");
            payload.Remove("createdAt");
            if (payload["item"] is JObject item)
            {
                item.Remove("objectId");
                item.Remove("slot");
                item.Remove("ownerLot");
                item.Remove("isLocked");
                item.Remove("isVaultItem");
            }
            payload["label"] = Label((string)payload["label"]);
            byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(Canonical(payload).ToString(Newtonsoft.Json.Formatting.None)));
            string hash = Convert.ToHexString(digest).ToLowerInvariant();
            // Creation is cold API work, outside the game loop. Stripe locks
            // coalesce simultaneous identical shares without serializing all users.
            lock (CreateGates[digest[0] % CreateGates.Length])
            {
                if (ContentTokens.TryGetValue(hash, out string existingToken))
                {
                    var existing = Resolve(existingToken);
                    if (existing != null) return existing;
                }
                var row = DOLDB<DBChatLink>.SelectObject(DB.Column(nameof(DBChatLink.ContentHash)).IsEqualTo(hash));
                if (row == null)
                {
                    string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
                    payload["id"] = token;
                    if (payload["item"] is JObject publicItem) publicItem["objectId"] = token;
                    payload["createdAt"] = DateTime.UtcNow;
                    payload["text"] = "[" + (string)payload["label"] + "|" + token + "]";
                    row = new DBChatLink { Token = token, ContentHash = hash,
                        Payload = payload.ToString(Newtonsoft.Json.Formatting.None), CreatedAt = DateTime.UtcNow };
                    try
                    {
                        if (!GameServer.Database.AddObject(row)) throw new InvalidOperationException("Could not save chat link.");
                    }
                    catch
                    {
                        // Another server process may have inserted this content.
                        row = DOLDB<DBChatLink>.SelectObject(DB.Column(nameof(DBChatLink.ContentHash)).IsEqualTo(hash));
                        if (row == null) throw;
                    }
                }
                Remember(row.Token, row.Payload);
                if (ContentTokens.TryAdd(hash, row.Token)) ContentOrder.Enqueue(hash);
                while (ContentTokens.Count > 4096 && ContentOrder.TryDequeue(out string oldest)) ContentTokens.TryRemove(oldest, out _);
                return JObject.Parse(row.Payload);
            }
        }
        private static void Remember(string token, string json)
        {
            if (Cache.TryAdd(token, json)) CacheOrder.Enqueue(token);
            while (Cache.Count > 4096 && CacheOrder.TryDequeue(out string oldest)) Cache.TryRemove(oldest, out _);
        }
        public static JObject Resolve(string token)
        {
            if (!IsToken(token)) return null;
            if (!Cache.TryGetValue(token, out string json))
            {
                var row = DOLDB<DBChatLink>.SelectObject(DB.Column(nameof(DBChatLink.Token)).IsEqualTo(token));
                if (row == null) return null;
                json = row.Payload;
                Remember(token, json);
            }
            return JObject.Parse(json);
        }
    }
}
