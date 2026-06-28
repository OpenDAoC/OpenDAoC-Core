using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&merchants",
        ePrivLevel.Admin,
        "Bulk merchant generation tools.",
        "/merchants create endgame <realm>")]
    public class MerchantsCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const double MinimumUtility = 60;
        private const int LootTemplateLookupBatchSize = 500;
        private const int MaxMerchantGuildNameLength = 48;
        private const int MaxMerchantNameLength = 32;
        private const int MaxOpenAiMerchantNames = 100;
        private const string OpenAiApiUrl = "https://api.openai.com/v1/chat/completions";

        private static readonly int[] SpawnOffsetX = { 0, 90, -90, 0, 0, 90, -90, 90, -90 };
        private static readonly int[] SpawnOffsetY = { 0, 0, 0, 90, -90, 90, 90, -90, -90 };
        private static readonly HttpClient HttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;

            if (args.Length != 4 ||
                !args[1].Equals("create", StringComparison.OrdinalIgnoreCase) ||
                !args[2].Equals("endgame", StringComparison.OrdinalIgnoreCase))
            {
                DisplaySyntax(client);
                return;
            }

            if (!TryParsePlayerRealm(args[3], out eRealm realm))
            {
                DisplayMessage(client, "Realm must be 1 (Albion), 2 (Midgard), or 3 (Hibernia).");
                return;
            }

            if (client.Player.CurrentRegion == null)
            {
                DisplayMessage(client, "You are not in a region.");
                return;
            }

            if (client.Player.CurrentRegion.IsInstance)
            {
                DisplayMessage(client, "Endgame merchants cannot be saved from an instanced region.");
                return;
            }

            try
            {
                CreateEndgameMerchants(client, realm);
            }
            catch (Exception ex)
            {
                Log.Error("Failed to create endgame merchants.", ex);
                DisplayMessage(client, $"Failed to create endgame merchants: {ex.Message}");
            }
        }

        private void CreateEndgameMerchants(GameClient client, eRealm realm)
        {
            GamePlayer player = client.Player;
            List<EndgameLootGroup> groups = LoadEndgameLootGroups(realm);

            if (groups.Count == 0)
            {
                DisplayMessage(client, $"No {GetRealmName(realm)} item templates found with realm {(int)realm}, utility > {MinimumUtility:0}, and a loottemplate record.");
                return;
            }

            int capacity = MerchantTradeItems.MAX_PAGES_IN_TRADEWINDOWS * MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS;
            List<EndgameMerchantBatch> batches = BuildMerchantBatches(groups, capacity);
            List<string> merchantNames = GetMerchantNames(batches.Count, realm, batches);
            string batchId = DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6);

            int createdMerchants = 0;
            int createdItems = 0;

            for (int merchantIndex = 0; merchantIndex < batches.Count; merchantIndex++)
            {
                EndgameMerchantBatch batch = batches[merchantIndex];
                string listId = $"bt_endgame_{GetRealmSlug(realm)}_{batchId}_{merchantIndex + 1:00}";
                List<DbMerchantItem> merchantItems = BuildMerchantItems(listId, batch.Group.Items, batch.ItemStart, batch.ItemCount);

                if (!GameServer.Database.AddObject(merchantItems))
                {
                    DisplayMessage(client, $"Failed to add merchant list {listId}; stopping after {createdMerchants} merchant(s).");
                    break;
                }

                GameMerchant merchant = BuildMerchant(
                    player,
                    realm,
                    merchantNames[merchantIndex],
                    BuildBatchGuildName(batch),
                    listId,
                    merchantItems,
                    batch.Group.Items,
                    batch.ItemStart,
                    batch.ItemCount,
                    merchantIndex);

                if (!TryAddMerchantToWorld(merchant, player))
                {
                    GameServer.Database.DeleteObject(merchantItems);
                    DisplayMessage(client, $"Failed to add merchant {merchant.Name} to the world; removed merchant list {listId} and stopped after {createdMerchants} merchant(s).");
                    break;
                }

                merchant.SaveIntoDatabase();

                createdMerchants++;
                createdItems += batch.ItemCount;
            }

            DisplayMessage(
                client,
                $"Created {createdMerchants} {GetRealmName(realm)} endgame merchant(s) from {groups.Count} loot list(s) with {createdItems} loot-backed item(s). Capacity per merchant: {capacity} slots.");
        }

        private static List<EndgameLootGroup> LoadEndgameLootGroups(eRealm realm)
        {
            List<DbItemTemplate> candidates = GameServer.Database.SelectObjects<DbItemTemplate>(
                DB.Column("Realm").IsEqualTo((int)realm)
                    .And(DB.Column("Utility").IsGreaterThan(MinimumUtility)));

            candidates.Sort(CompareItemsAlphabetically);

            HashSet<string> candidateIds = new(StringComparer.OrdinalIgnoreCase);
            foreach (DbItemTemplate item in candidates)
            {
                if (!string.IsNullOrWhiteSpace(item.Id_nb))
                    candidateIds.Add(item.Id_nb);
            }

            Dictionary<string, string> firstLootListByItemId = LoadFirstLootListByItemId(candidateIds);
            HashSet<string> seenItems = new(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, EndgameLootGroup> groupsByLootListId = new(StringComparer.OrdinalIgnoreCase);

            foreach (DbItemTemplate item in candidates)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.Id_nb))
                    continue;

                if (!seenItems.Add(item.Id_nb) || !firstLootListByItemId.TryGetValue(item.Id_nb, out string lootListId))
                    continue;

                if (!groupsByLootListId.TryGetValue(lootListId, out EndgameLootGroup group))
                {
                    group = new EndgameLootGroup
                    {
                        LootListId = lootListId,
                        MerchantGuildName = BuildMerchantGuildName(lootListId)
                    };
                    groupsByLootListId.Add(lootListId, group);
                }

                group.Items.Add(item);
            }

            List<EndgameLootGroup> groups = new(groupsByLootListId.Values);
            foreach (EndgameLootGroup group in groups)
                group.Items.Sort(CompareItemsAlphabetically);

            groups.Sort(CompareGroupsAlphabetically);
            return groups;
        }

        private static Dictionary<string, string> LoadFirstLootListByItemId(HashSet<string> candidateIds)
        {
            Dictionary<string, DbLootTemplate> firstLootTemplateByItemId = new(StringComparer.OrdinalIgnoreCase);

            if (candidateIds.Count == 0)
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            List<string> batch = new(LootTemplateLookupBatchSize);

            foreach (string itemId in candidateIds)
            {
                batch.Add(itemId);

                if (batch.Count >= LootTemplateLookupBatchSize)
                {
                    AddFirstLootTemplateMatches(batch, firstLootTemplateByItemId);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
                AddFirstLootTemplateMatches(batch, firstLootTemplateByItemId);

            Dictionary<string, string> firstLootListByItemId = new(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, DbLootTemplate> entry in firstLootTemplateByItemId)
                firstLootListByItemId[entry.Key] = entry.Value.TemplateName;

            return firstLootListByItemId;
        }

        private static void AddFirstLootTemplateMatches(List<string> itemIds, Dictionary<string, DbLootTemplate> firstLootTemplateByItemId)
        {
            List<DbLootTemplate> lootTemplates = GameServer.Database.SelectObjects<DbLootTemplate>(
                DB.Column("ItemTemplateID").IsIn(itemIds));

            foreach (DbLootTemplate lootTemplate in lootTemplates)
            {
                if (lootTemplate == null ||
                    string.IsNullOrWhiteSpace(lootTemplate.ItemTemplateID) ||
                    string.IsNullOrWhiteSpace(lootTemplate.TemplateName))
                {
                    continue;
                }

                if (!firstLootTemplateByItemId.TryGetValue(lootTemplate.ItemTemplateID, out DbLootTemplate current) ||
                    CompareLootTemplates(lootTemplate, current) < 0)
                {
                    firstLootTemplateByItemId[lootTemplate.ItemTemplateID] = lootTemplate;
                }
            }
        }

        private static List<EndgameMerchantBatch> BuildMerchantBatches(List<EndgameLootGroup> groups, int capacity)
        {
            List<EndgameMerchantBatch> batches = new();

            foreach (EndgameLootGroup group in groups)
            {
                int splitCount = (group.Items.Count + capacity - 1) / capacity;

                for (int splitIndex = 0; splitIndex < splitCount; splitIndex++)
                {
                    int itemStart = splitIndex * capacity;
                    int itemCount = Math.Min(capacity, group.Items.Count - itemStart);
                    batches.Add(new EndgameMerchantBatch
                    {
                        Group = group,
                        ItemStart = itemStart,
                        ItemCount = itemCount,
                        SplitIndex = splitIndex,
                        SplitCount = splitCount
                    });
                }
            }

            return batches;
        }

        private static List<DbMerchantItem> BuildMerchantItems(string listId, List<DbItemTemplate> items, int start, int count)
        {
            List<DbMerchantItem> merchantItems = new(count);

            for (int i = 0; i < count; i++)
            {
                int slotIndex = i;
                merchantItems.Add(new DbMerchantItem
                {
                    ItemListID = listId,
                    ItemTemplateID = items[start + i].Id_nb,
                    PageNumber = slotIndex / MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS,
                    SlotPosition = slotIndex % MerchantTradeItems.MAX_ITEM_IN_TRADEWINDOWS,
                    StockCount = 1
                });
            }

            return merchantItems;
        }

        private static GameMerchant BuildMerchant(
            GamePlayer player,
            eRealm realm,
            string merchantName,
            string guildName,
            string listId,
            List<DbMerchantItem> merchantItems,
            List<DbItemTemplate> items,
            int itemStart,
            int itemCount,
            int merchantIndex)
        {
            List<MerchantRow> rows = new(itemCount);

            for (int i = 0; i < itemCount; i++)
            {
                rows.Add(new MerchantRow
                {
                    DbMerchantItem = merchantItems[i],
                    DbItemTemplate = items[itemStart + i]
                });
            }

            GetSpawnOffset(merchantIndex, out int xOffset, out int yOffset);

            return new GameMerchant
            {
                X = player.X + xOffset,
                Y = player.Y + yOffset,
                Z = player.Z,
                CurrentRegion = player.CurrentRegion,
                Heading = player.Heading,
                Level = 50,
                Realm = realm,
                Name = merchantName,
                Model = 9,
                MaxSpeedBase = 200,
                GuildName = guildName,
                Size = 50,
                TradeItems = new PreloadedMerchantTradeItems(listId, rows)
            };
        }

        private static bool TryAddMerchantToWorld(GameMerchant merchant, GamePlayer player)
        {
            if (merchant.AddToWorld())
                return true;

            merchant.X = player.X;
            merchant.Y = player.Y;
            merchant.Z = player.Z;
            merchant.CurrentRegion = player.CurrentRegion;
            return merchant.AddToWorld();
        }

        private static void GetSpawnOffset(int merchantIndex, out int xOffset, out int yOffset)
        {
            if (merchantIndex < SpawnOffsetX.Length)
            {
                xOffset = SpawnOffsetX[merchantIndex];
                yOffset = SpawnOffsetY[merchantIndex];
                return;
            }

            int index = merchantIndex - SpawnOffsetX.Length;
            int column = index % 5 - 2;
            int row = index / 5 + 2;
            xOffset = column * 120;
            yOffset = row * 120;
        }

        private static string BuildBatchGuildName(EndgameMerchantBatch batch)
        {
            string guildName = batch.Group.MerchantGuildName;

            if (batch.SplitCount <= 1)
                return guildName;

            string suffix = $" {batch.SplitIndex + 1}";
            int maxBaseLength = Math.Max(1, MaxMerchantGuildNameLength - suffix.Length);
            return TrimToLength(guildName, maxBaseLength) + suffix;
        }

        private static string BuildMerchantGuildName(string lootListId)
        {
            string sourceName = BuildReadableSourceName(lootListId);
            int maxBaseLength = Math.Max(1, MaxMerchantGuildNameLength - "'s Merchant".Length);
            sourceName = TrimToLength(sourceName, maxBaseLength);

            string suffix = sourceName.EndsWith("s", StringComparison.OrdinalIgnoreCase) ? "' Merchant" : "'s Merchant";
            return sourceName + suffix;
        }

        private static string BuildReadableSourceName(string lootListId)
        {
            if (string.IsNullOrWhiteSpace(lootListId))
                return "Unknown Loot";

            StringBuilder ascii = new();
            foreach (char c in lootListId.Trim())
            {
                if (c >= 32 && c <= 126)
                    ascii.Append(c);
            }

            string value = ascii.ToString();
            value = Regex.Replace(value, @"[_.-]+", " ");
            value = Regex.Replace(value, @"([a-z])([A-Z])", "$1 $2");
            value = Regex.Replace(value, @"\s+", " ").Trim();

            if (string.IsNullOrWhiteSpace(value))
                return "Unknown Loot";

            if (value.Equals(value.ToLowerInvariant(), StringComparison.Ordinal) ||
                value.Equals(value.ToUpperInvariant(), StringComparison.Ordinal))
            {
                value = TitleCaseWords(value);
            }

            return value;
        }

        private static string TitleCaseWords(string value)
        {
            string[] words = value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            StringBuilder result = new();

            for (int i = 0; i < words.Length; i++)
            {
                if (i > 0)
                    result.Append(' ');

                string word = words[i];
                result.Append(char.ToUpperInvariant(word[0]));

                if (word.Length > 1)
                    result.Append(word.Substring(1).ToLowerInvariant());
            }

            return result.ToString();
        }

        private static List<string> GetMerchantNames(int count, eRealm realm, List<EndgameMerchantBatch> batches)
        {
            List<string> names = BuildFallbackNames(count, realm);
            string apiKey = OpenAiRuntimeSettings.ApiKey;

            if (string.IsNullOrWhiteSpace(apiKey) || count > MaxOpenAiMerchantNames)
                return names;

            try
            {
                List<string> openAiNames = GenerateNamesWithOpenAiAsync(count, realm, batches, apiKey).GetAwaiter().GetResult();

                for (int i = 0; i < count && i < openAiNames.Count; i++)
                {
                    string name = SanitizeMerchantName(openAiNames[i]);
                    if (!string.IsNullOrWhiteSpace(name))
                        names[i] = name;
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"OpenAI endgame merchant naming failed, using fallback names: {ex.Message}");
            }

            return EnsureUniqueNames(names, realm);
        }

        private static async System.Threading.Tasks.Task<List<string>> GenerateNamesWithOpenAiAsync(int count, eRealm realm, List<EndgameMerchantBatch> batches, string apiKey)
        {
            var requestBody = new
            {
                model = "gpt-4o-mini",
                messages = new[]
                {
                    new
                    {
                        role = "system",
                        content = "You name Dark Age of Camelot-style RPG merchants. Return only a JSON array of strings. Names must be short, loreful, readable, and not modern or jokey."
                    },
                    new
                    {
                        role = "user",
                        content = BuildOpenAiPrompt(count, realm, batches)
                    }
                },
                max_tokens = Math.Min(2500, 80 + count * 18),
                temperature = 0.85
            };

            using HttpRequestMessage message = new(HttpMethod.Post, OpenAiApiUrl)
            {
                Content = new StringContent(JsonConvert.SerializeObject(requestBody), Encoding.UTF8, "application/json")
            };
            message.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);

            Log.Info($"OpenAI API call from {nameof(MerchantsCommandHandler)}.{nameof(GenerateNamesWithOpenAiAsync)}");
            using HttpResponseMessage response = await HttpClient.SendAsync(message);
            string responseContent = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"OpenAI API error: {response.StatusCode} - {responseContent}");

            JObject apiResponse = JObject.Parse(responseContent);
            string content = apiResponse["choices"]?[0]?["message"]?["content"]?.ToString() ?? string.Empty;
            return ParseNameArray(content);
        }

        private static string BuildOpenAiPrompt(int count, eRealm realm, List<EndgameMerchantBatch> batches)
        {
            StringBuilder prompt = new();
            prompt.AppendLine($"Generate exactly {count} personal NPC name(s) for {GetRealmName(realm)} endgame loot merchants.");
            prompt.AppendLine("Constraints: each name 2-4 words, 32 characters or fewer, plain ASCII, no titles like Merchant or Vendor, no numbering.");
            prompt.AppendLine("Each NPC already has a guild label based on the loot source. Do not repeat the guild label in the name.");
            prompt.AppendLine("Merchant guild labels:");

            int sampleCount = Math.Min(batches.Count, 18);
            for (int i = 0; i < sampleCount; i++)
                prompt.AppendLine("- " + LimitForPrompt(BuildBatchGuildName(batches[i]), 80));

            return prompt.ToString();
        }

        private static List<string> ParseNameArray(string content)
        {
            string json = ExtractJsonArray(content);
            JArray array = JArray.Parse(json);
            List<string> names = new(array.Count);

            foreach (JToken token in array)
            {
                string name = token?.ToString();
                if (!string.IsNullOrWhiteSpace(name))
                    names.Add(name);
            }

            return names;
        }

        private static string ExtractJsonArray(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new JsonException("Model returned an empty response.");

            string trimmed = value.Trim();
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                trimmed = Regex.Replace(trimmed, "^```(?:json)?\\s*", string.Empty, RegexOptions.IgnoreCase).Trim();
                trimmed = Regex.Replace(trimmed, "\\s*```$", string.Empty).Trim();
            }

            int start = trimmed.IndexOf('[');
            int end = trimmed.LastIndexOf(']');

            if (start >= 0 && end > start)
                return trimmed.Substring(start, end - start + 1);

            return trimmed;
        }

        private static List<string> BuildFallbackNames(int count, eRealm realm)
        {
            string[] baseNames = realm switch
            {
                eRealm.Albion => new[] { "Aldren Vaultkeeper", "Ysane Brightcoin", "Cedric Relicward", "Maerwynn Silverscale" },
                eRealm.Midgard => new[] { "Eirik Hoardkeeper", "Svanhild Runehand", "Torvald Oathgold", "Astrid Frostledger" },
                eRealm.Hibernia => new[] { "Caerwyn Leafvault", "Niamh Brightweave", "Eoghan Thornledger", "Siofra Mooncache" },
                _ => new[] { "Endgame Armorer" }
            };

            List<string> names = new(count);
            for (int i = 0; i < count; i++)
            {
                string baseName = baseNames[i % baseNames.Length];
                names.Add(i < baseNames.Length ? baseName : $"{baseName} {i + 1}");
            }

            return names;
        }

        private static List<string> EnsureUniqueNames(List<string> names, eRealm realm)
        {
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < names.Count; i++)
            {
                string name = SanitizeMerchantName(names[i]);
                if (string.IsNullOrWhiteSpace(name))
                    name = BuildFallbackNames(i + 1, realm)[i];

                if (!seen.Add(name))
                {
                    string baseName = name;
                    for (int suffixValue = 2; suffixValue < 1000; suffixValue++)
                    {
                        string suffix = suffixValue.ToString();
                        int maxBaseLength = Math.Max(1, MaxMerchantNameLength - suffix.Length - 1);
                        name = TrimToLength(baseName, maxBaseLength) + " " + suffix;

                        if (seen.Add(name))
                            break;
                    }
                }

                names[i] = name;
            }

            return names;
        }

        private static string SanitizeMerchantName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            StringBuilder result = new();
            foreach (char c in value.Trim().Trim('"', '\''))
            {
                if (c >= 32 && c <= 126)
                    result.Append(c);
            }

            string name = Regex.Replace(result.ToString(), "\\s+", " ").Trim();
            return TrimToLength(name, MaxMerchantNameLength);
        }

        private static string TrimToLength(string value, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length <= maxLength)
                return value;

            string trimmed = value.Substring(0, maxLength).TrimEnd();
            int lastSpace = trimmed.LastIndexOf(' ');

            if (lastSpace > 8)
                trimmed = trimmed.Substring(0, lastSpace);

            return trimmed.TrimEnd(',', '.', ';', ':', '-', ' ');
        }

        private static string LimitForPrompt(string value, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            string trimmed = value.Trim();
            return trimmed.Length <= maxLength ? trimmed : trimmed.Substring(0, maxLength);
        }

        private static bool TryParsePlayerRealm(string value, out eRealm realm)
        {
            realm = eRealm.None;

            if (!byte.TryParse(value, out byte realmValue))
                return false;

            if (realmValue < (byte)eRealm._FirstPlayerRealm || realmValue > (byte)eRealm._LastPlayerRealm)
                return false;

            realm = (eRealm)realmValue;
            return true;
        }

        private static int CompareItemsAlphabetically(DbItemTemplate left, DbItemTemplate right)
        {
            if (ReferenceEquals(left, right))
                return 0;

            if (left == null)
                return 1;

            if (right == null)
                return -1;

            int name = string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase);
            if (name != 0)
                return name;

            return string.Compare(left.Id_nb, right.Id_nb, StringComparison.OrdinalIgnoreCase);
        }

        private static int CompareGroupsAlphabetically(EndgameLootGroup left, EndgameLootGroup right)
        {
            if (ReferenceEquals(left, right))
                return 0;

            if (left == null)
                return 1;

            if (right == null)
                return -1;

            int guild = string.Compare(left.MerchantGuildName, right.MerchantGuildName, StringComparison.OrdinalIgnoreCase);
            if (guild != 0)
                return guild;

            return string.Compare(left.LootListId, right.LootListId, StringComparison.OrdinalIgnoreCase);
        }

        private static int CompareLootTemplates(DbLootTemplate left, DbLootTemplate right)
        {
            if (ReferenceEquals(left, right))
                return 0;

            if (left == null)
                return 1;

            if (right == null)
                return -1;

            int template = string.Compare(left.TemplateName, right.TemplateName, StringComparison.OrdinalIgnoreCase);
            if (template != 0)
                return template;

            return string.Compare(left.ObjectId, right.ObjectId, StringComparison.OrdinalIgnoreCase);
        }

        private static string GetRealmName(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => "Albion",
                eRealm.Midgard => "Midgard",
                eRealm.Hibernia => "Hibernia",
                _ => "Unknown"
            };
        }

        private static string GetRealmSlug(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => "albion",
                eRealm.Midgard => "midgard",
                eRealm.Hibernia => "hibernia",
                _ => "unknown"
            };
        }

        private sealed class EndgameLootGroup
        {
            public string LootListId { get; set; }
            public string MerchantGuildName { get; set; }
            public List<DbItemTemplate> Items { get; } = new();
        }

        private sealed class EndgameMerchantBatch
        {
            public EndgameLootGroup Group { get; set; }
            public int ItemStart { get; set; }
            public int ItemCount { get; set; }
            public int SplitIndex { get; set; }
            public int SplitCount { get; set; }
        }

        private sealed class PreloadedMerchantTradeItems : MerchantTradeItems
        {
            public PreloadedMerchantTradeItems(string itemsListId, List<MerchantRow> rows)
                : base(null)
            {
                m_itemsListID = itemsListId;
                MerchantItems = rows;
            }
        }
    }
}
