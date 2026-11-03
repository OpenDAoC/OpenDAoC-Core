using System;
using System.Collections.Concurrent;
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

    /// <summary>
    /// The item a reforge was made from: everything the keep forge rules measure a reforge against, and what
    /// Reset restores.
    /// </summary>
    public sealed class TemplateReforgeBase
    {
        public string id_nb { get; set; }
        public string name { get; set; }
        public bool reforged { get; set; }
        public int objectType { get; set; }
        public int level { get; set; }
        public bool stacked { get; set; }
        public double utility { get; set; }
        public List<TemplateReforgeBonus> bonuses { get; set; }
    }

    /// <summary>
    /// An item the template builder reforged, carrying the item it was made from. Its stats were checked
    /// against the keep forge rules when saved. Like the keep forge, a reforge is measured against the item as
    /// it was, so a unique item (one already reforged in game included) is its own base.
    /// </summary>
    public sealed class TemplateReforgedItem : AppInventoryItem
    {
        private static readonly ConcurrentDictionary<string, (long version, TemplateReforgeBase reforgeBase)> TemplateBases = new(StringComparer.OrdinalIgnoreCase);

        public TemplateReforgeBase reforgeBase { get; set; }

        public TemplateReforgedItem()
        {
        }

        private TemplateReforgedItem(DbItemTemplate original) : base(original)
        {
            reforgeBase = GetTemplateBase(template: original);
        }

        public static bool IsReforged(JObject data)
        {
            return data?["reforged"]?.Value<bool>() == true;
        }

        public static TemplateReforgeBase CreateBase(DbInventoryItem item)
        {
            List<KeepReforgeStatLine> lines = KeepReforgeService.GetBonusLines(item: item, reforgeableOnly: false);
            List<TemplateReforgeBonus> bonuses = new(lines.Count);
            foreach (KeepReforgeStatLine line in lines)
                bonuses.Add(new TemplateReforgeBonus { type = line.property, value = line.value });

            return new TemplateReforgeBase
            {
                id_nb = item.Id_nb,
                name = item.Name,
                reforged = KeepReforgeService.IsKeepReforged(item: item),
                objectType = item.Object_Type,
                level = item.Level,
                stacked = KeepReforgeService.IsStacked(item: item),
                utility = KeepReforgeService.GetItemUtility(item: item),
                bonuses = bonuses,
            };
        }

        /// <summary>
        /// The base of an ordinary item, built once per item for the current item data. Listing templates reuses
        /// it rather than rebuilding it for every reforged item shown.
        /// </summary>
        public static TemplateReforgeBase GetTemplateBase(DbItemTemplate template)
        {
            long version = AppInventoryItemDtoCache.TemplateVersion;
            if (TemplateBases.TryGetValue(key: template.Id_nb, value: out var cached) && cached.version == version)
                return cached.reforgeBase;

            TemplateReforgeBase created = CreateBase(item: new DbInventoryItem(template));
            TemplateBases[template.Id_nb] = (version, created);
            return created;
        }

        /// <summary>
        /// Checks the requested lines, in the order entered, against the keep forge rules for the item its base
        /// describes. <paramref name="error"/> is the bare reason; the caller names the item.
        /// </summary>
        public static bool TryValidate(JObject source, TemplateReforgeBase reforgeBase, out List<KeepReforgeStatLine> lines, out string error)
        {
            if (!TryReadLines(source: source, lines: out lines, error: out error))
                return false;

            List<KeepReforgeStatLine> currentStats = new(reforgeBase.bonuses.Count);
            Dictionary<int, int> keptLines = new();
            foreach (TemplateReforgeBonus bonus in reforgeBase.bonuses)
            {
                if (KeepReforgeService.IsReforgeableLine(property: bonus.type, value: bonus.value))
                    currentStats.Add(new KeepReforgeStatLine { property = bonus.type, value = bonus.value });
                else if (KeepReforgeService.IsKeptLine(property: bonus.type, value: bonus.value))
                    keptLines[bonus.type] = bonus.value;
            }

            int requestedKeptLines = 0;
            foreach (KeepReforgeStatLine line in lines)
            {
                if (!KeepReforgeService.IsKeptLine(property: line.property, value: line.value))
                    continue;

                if (!keptLines.TryGetValue(key: line.property, value: out int keptValue) || keptValue != line.value)
                {
                    error = $"{SkillBase.GetPropertyName((eProperty)line.property)} must stay as it was on the original item";
                    return false;
                }

                requestedKeptLines++;
            }

            if (requestedKeptLines != keptLines.Count)
            {
                error = "lines a reforge can't change must stay on the item";
                return false;
            }

            KeepReforgeValidationResult validation = KeepReforgeService.ValidateStats(
                objectType: reforgeBase.objectType,
                stacked: reforgeBase.stacked,
                storedUtility: reforgeBase.utility,
                itemLevel: reforgeBase.level,
                currentStats: currentStats,
                requestedStats: lines);
            if (!validation.success)
            {
                error = validation.error;
                return false;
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
            if (!TryReadLines(source: stored, lines: out List<KeepReforgeStatLine> lines, error: out _))
                return LoadUnreforged(stored: stored);

            TemplateReforgedItem item;
            if (stored[TemplateItemStorage.SnapshotKey] is JObject snapshot && stored[TemplateItemStorage.BaseKey] is JObject storedBase)
            {
                item = snapshot.ToObject<TemplateReforgedItem>();
                item.reforgeBase = storedBase.ToObject<TemplateReforgeBase>();
            }
            else
            {
                DbItemTemplate original = StartDbCache.GetItemTemplate(idNb: stored["id_nb"]?.ToString() ?? string.Empty);
                if (original == null)
                    return null;

                item = new TemplateReforgedItem(original: original);
            }

            item.ApplyLines(lines: lines);
            item.reforged = false;
            item.name = KeepReforgeService.GetReforgedItemName(name: item.reforgeBase.name ?? item.name);
            return item;
        }

        private static AppInventoryItem LoadUnreforged(JObject stored)
        {
            if (stored[TemplateItemStorage.SnapshotKey] is JObject snapshot)
                return snapshot.ToObject<AppInventoryItem>();

            DbItemTemplate original = StartDbCache.GetItemTemplate(idNb: stored["id_nb"]?.ToString() ?? string.Empty);
            return original == null ? null : new AppInventoryItem(template: original);
        }

        private void ApplyLines(List<KeepReforgeStatLine> lines)
        {
            int[] types = new int[TemplateBonusFields.Slots];
            int[] values = new int[TemplateBonusFields.Slots];
            double total = 0;
            for (int i = 0; i < lines.Count && i < TemplateBonusFields.Slots; i++)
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
            lines = new List<KeepReforgeStatLine>(TemplateBonusFields.Slots);
            HashSet<int> seen = new(TemplateBonusFields.Slots);
            error = null;
            for (int i = 0; i < TemplateBonusFields.Slots; i++)
            {
                int property = TemplateBonusFields.ReadType(source: source, slot: i);
                int value = TemplateBonusFields.ReadValue(source: source, slot: i);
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
