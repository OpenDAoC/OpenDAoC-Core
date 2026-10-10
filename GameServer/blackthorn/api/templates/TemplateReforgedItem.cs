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

    public sealed class TemplateReforgeBase
    {
        public double utility { get; set; }
        public List<TemplateReforgeBonus> bonuses { get; set; }
    }

    /// <summary>
    /// A database item whose stats were reforged in the template builder. Its stats pass the same
    /// <see cref="KeepReforgeService.ValidateStats"/> rules a keep forge order does, and it carries the
    /// original item's stats so the builder can keep measuring edits against them.
    /// </summary>
    public sealed class TemplateReforgedItem : AppInventoryItem
    {
        private const int BonusSlots = 10;

        public TemplateReforgeBase reforgeBase { get; set; }

        private TemplateReforgedItem(DbItemTemplate template, DbInventoryItem original, List<KeepReforgeStatLine> stats, double finalUtility) : base(template)
        {
            List<KeepReforgeStatLine> originalLines = KeepReforgeService.GetBonusLines(item: original, reforgeableOnly: false);
            List<TemplateReforgeBonus> originalBonuses = new(originalLines.Count);
            foreach (KeepReforgeStatLine line in originalLines)
                originalBonuses.Add(new TemplateReforgeBonus { type = line.property, value = line.value });

            reforgeBase = new TemplateReforgeBase { utility = utility, bonuses = originalBonuses };
            name = KeepReforgeService.GetReforgedItemName(name);
            utility = finalUtility;

            int[] types = new int[BonusSlots];
            int[] values = new int[BonusSlots];
            for (int i = 0; i < stats.Count && i < BonusSlots; i++)
            {
                types[i] = stats[i].property;
                values[i] = stats[i].value;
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
        }

        public static bool IsReforged(JObject data)
        {
            return data?["reforged"]?.Value<bool>() == true;
        }

        /// <summary>
        /// The item a reforge was made from. A keep-forged item's id is "&lt;original id&gt;#&lt;unique id&gt;",
        /// so an item imported from the game resolves to the item it was reforged from.
        /// </summary>
        public static DbItemTemplate FindOriginalTemplate(string id_nb)
        {
            if (string.IsNullOrEmpty(id_nb))
                return null;

            DbItemTemplate template = StartDbCache.GetItemTemplate(id_nb);
            if (template != null)
                return template;

            int separator = id_nb.IndexOf(DbItemUnique.UNIQUE_SEPARATOR, StringComparison.Ordinal);
            return separator > 0 ? StartDbCache.GetItemTemplate(id_nb.Substring(0, separator)) : null;
        }

        /// <summary>Returns the reforged item, or the original item when the stored stats no longer pass the reforge rules.</summary>
        public static AppInventoryItem Create(DbItemTemplate template, JObject reforgedBonuses)
        {
            DbInventoryItem original = new(template);
            KeepReforgeValidationResult validation = KeepReforgeService.ValidateStats(item: original, requestedStats: ReadLines(reforgedBonuses));
            return validation.success
                ? new TemplateReforgedItem(template: template, original: original, stats: validation.stats, finalUtility: validation.finalUtility)
                : new AppInventoryItem(template);
        }

        public static bool TryCreateStoredData(JObject source, out JObject stored, out string error)
        {
            stored = null;
            DbItemTemplate template = FindOriginalTemplate(source["id_nb"]?.ToString());
            if (template == null)
            {
                error = "the item it was reforged from could not be found";
                return false;
            }

            KeepReforgeValidationResult validation = KeepReforgeService.ValidateStats(item: new DbInventoryItem(template), requestedStats: ReadLines(source));
            if (!validation.success)
            {
                error = validation.error;
                return false;
            }

            stored = new JObject
            {
                ["id_nb"] = template.Id_nb,
                ["reforged"] = true,
            };

            for (int i = 0; i < BonusSlots; i++)
            {
                bool hasLine = i < validation.stats.Count;
                stored[$"bonus{i + 1}Type"] = hasLine ? validation.stats[i].property : 0;
                stored[$"bonus{i + 1}"] = hasLine ? validation.stats[i].value : 0;
            }

            error = null;
            return true;
        }

        private static List<KeepReforgeStatLine> ReadLines(JObject source)
        {
            List<KeepReforgeStatLine> lines = new(BonusSlots);
            for (int i = 1; i <= BonusSlots; i++)
            {
                int property = source[$"bonus{i}Type"]?.Value<int>() ?? 0;
                int value = source[$"bonus{i}"]?.Value<int>() ?? 0;
                if (property > 0 && value != 0)
                    lines.Add(new KeepReforgeStatLine { property = property, value = value });
            }

            return lines;
        }
    }
}
