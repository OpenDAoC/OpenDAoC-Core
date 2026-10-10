using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.Scripts;
using Newtonsoft.Json.Linq;

namespace DOL.GS
{
    public sealed class TemplateReforgeBonus
    {
        public int type { get; set; }
        public int value { get; set; }
    }

    /// <summary>The item a reforge was made from: what its stats are measured against and what Reset restores.</summary>
    public sealed class TemplateReforgeBase
    {
        public string id_nb { get; set; }
        public string name { get; set; }
        public bool reforged { get; set; }
        public double utility { get; set; }
        public List<TemplateReforgeBonus> bonuses { get; set; }
    }

    /// <summary>
    /// An item the template builder reforged, carrying the item it was made from. Its stats were checked
    /// against <see cref="KeepReforgeService.ValidateStats"/> when saved. Like the keep forge, a reforge is
    /// measured against the item as it was, so a unique item (one already reforged in game included) is
    /// its own base.
    /// </summary>
    public sealed class TemplateReforgedItem : AppInventoryItem
    {
        private const int BonusSlots = 10;
        private const string BaseKey = "base";

        public TemplateReforgeBase reforgeBase { get; set; }

        public TemplateReforgedItem()
        {
        }

        private TemplateReforgedItem(DbItemTemplate original) : base(original)
        {
            reforgeBase = CreateBase(original: original, keepReforged: false);
        }

        public static bool IsReforged(JObject data)
        {
            return data?["reforged"]?.Value<bool>() == true;
        }

        public static TemplateReforgeBase CreateBase(DbItemTemplate original, bool keepReforged)
        {
            List<KeepReforgeStatLine> lines = KeepReforgeService.GetBonusLines(item: new DbInventoryItem(original), reforgeableOnly: false);
            List<TemplateReforgeBonus> bonuses = new(lines.Count);
            foreach (KeepReforgeStatLine line in lines)
                bonuses.Add(new TemplateReforgeBonus { type = line.property, value = line.value });

            return new TemplateReforgeBase
            {
                id_nb = original.Id_nb,
                name = original.Name,
                reforged = keepReforged,
                utility = original.Utility > 0 ? original.Utility : ItemUtilityCalculator.GetTotalUtility(original),
                bonuses = bonuses,
            };
        }

        /// <summary>Checks a builder reforge against the keep forge rules and returns what to store, in the order it was entered.</summary>
        public static bool TryCreateStoredData(JObject source, out JObject stored, out string error)
        {
            stored = null;
            string id_nb = source["id_nb"]?.ToString();
            if (!TemplateItemStorage.TryResolveItem(id_nb: id_nb, item: out DbItemTemplate original, keepReforged: out bool keepReforged))
            {
                error = $"{id_nb} can't be reforged: the item could not be found";
                return false;
            }

            if (!TryReadLines(source: source, lines: out List<KeepReforgeStatLine> lines, error: out error))
            {
                error = $"{original.Name} can't be reforged that way: {error}";
                return false;
            }

            KeepReforgeValidationResult validation = KeepReforgeService.ValidateStats(item: new DbInventoryItem(original), requestedStats: lines);
            if (!validation.success)
            {
                error = $"{original.Name} can't be reforged that way: {validation.error}";
                return false;
            }

            stored = new JObject
            {
                ["id_nb"] = original.Id_nb,
                ["reforged"] = true,
            };

            for (int i = 0; i < BonusSlots; i++)
            {
                bool hasLine = i < lines.Count;
                stored[$"bonus{i + 1}Type"] = hasLine ? lines[i].property : 0;
                stored[$"bonus{i + 1}"] = hasLine ? lines[i].value : 0;
            }

            // A unique item isn't in the item cache, so it and its base are stored whole.
            if (original is DbItemUnique unique)
            {
                stored[TemplateItemStorage.SnapshotKey] = TemplateItemStorage.CreateSnapshot(unique: unique, keepReforged: keepReforged);
                stored[BaseKey] = JObject.FromObject(CreateBase(original: unique, keepReforged: keepReforged));
            }

            error = null;
            return true;
        }

        /// <summary>
        /// Rebuilds a stored builder reforge. Its stats passed the reforge rules when they were saved; stats
        /// that no longer read cleanly bring back the item it was made from rather than part of the reforge.
        /// </summary>
        public static AppInventoryItem Load(JObject stored)
        {
            TemplateReforgedItem item;
            if (stored[TemplateItemStorage.SnapshotKey] is JObject snapshot && stored[BaseKey] is JObject storedBase)
            {
                if (!TryReadLines(source: stored, lines: out List<KeepReforgeStatLine> uniqueLines, error: out _))
                    return snapshot.ToObject<AppInventoryItem>();

                item = snapshot.ToObject<TemplateReforgedItem>();
                item.reforgeBase = storedBase.ToObject<TemplateReforgeBase>();
                item.ApplyLines(uniqueLines);
            }
            else
            {
                string id_nb = stored["id_nb"]?.ToString();
                DbItemTemplate original = string.IsNullOrEmpty(id_nb) ? null : StartDbCache.GetItemTemplate(id_nb);
                if (original == null)
                    return null;

                if (!TryReadLines(source: stored, lines: out List<KeepReforgeStatLine> lines, error: out _))
                    return new AppInventoryItem(original);

                item = new TemplateReforgedItem(original);
                item.ApplyLines(lines);
            }

            item.reforged = false;
            item.name = KeepReforgeService.GetReforgedItemName(item.reforgeBase.name ?? item.name);
            return item;
        }

        private void ApplyLines(List<KeepReforgeStatLine> lines)
        {
            int[] types = new int[BonusSlots];
            int[] values = new int[BonusSlots];
            double total = 0;
            for (int i = 0; i < lines.Count && i < BonusSlots; i++)
            {
                types[i] = lines[i].property;
                values[i] = lines[i].value;
                total += KeepReforgeService.GetUtility(property: types[i], value: values[i]);
            }

            bonus1Type = types[0]; bonus1 = values[0];
            bonus2Type = types[1]; bonus2 = values[1];
            bonus3Type = types[2]; bonus3 = values[2];
            bonus4Type = types[3]; bonus4 = values[3];
            bonus5Type = types[4]; bonus5 = values[4];
            bonus6Type = types[5]; bonus6 = values[5];
            bonus7Type = types[6]; bonus7 = values[6];
            bonus8Type = types[7]; bonus8 = values[7];
            bonus9Type = types[8]; bonus9 = values[8];
            bonus10Type = types[9]; bonus10 = values[9];
            utility = Math.Round(total, 2);
        }

        /// <summary>
        /// Reads the requested lines in the order entered. A repeated property is refused rather than merged:
        /// the keep forge merges repeats before counting lines, so a repeat would get extra lines past the limit.
        /// </summary>
        private static bool TryReadLines(JObject source, out List<KeepReforgeStatLine> lines, out string error)
        {
            lines = new List<KeepReforgeStatLine>(BonusSlots);
            HashSet<int> seen = new(BonusSlots);
            error = null;
            for (int i = 1; i <= BonusSlots; i++)
            {
                int property = source[$"bonus{i}Type"]?.Value<int>() ?? 0;
                int value = source[$"bonus{i}"]?.Value<int>() ?? 0;
                if (property <= 0 || value == 0)
                    continue;

                if (value < 0)
                {
                    error = "stat values can't be negative";
                    return false;
                }

                if (!seen.Add(property))
                {
                    error = $"{SkillBase.GetPropertyName((eProperty)property)} appears more than once";
                    return false;
                }

                lines.Add(new KeepReforgeStatLine { property = property, value = value });
            }

            return true;
        }
    }
}
