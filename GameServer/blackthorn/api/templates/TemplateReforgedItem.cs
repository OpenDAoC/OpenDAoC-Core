using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.API;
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
    /// A database item whose stats were reforged in the template builder. It carries the
    /// original item's stats so the builder can keep measuring edits against them.
    /// </summary>
    public sealed class TemplateReforgedItem : AppInventoryItem
    {
        private const int BonusSlots = 10;

        public TemplateReforgeBase reforgeBase { get; set; }

        public TemplateReforgedItem(DbItemTemplate template, JObject reforgedBonuses) : base(template)
        {
            reforgeBase = new TemplateReforgeBase
            {
                utility = utility,
                bonuses = ReadTemplateBonuses(template),
            };

            int[] types = new int[BonusSlots];
            int[] values = new int[BonusSlots];
            double reforgedUtility = 0;
            for (int i = 0; i < BonusSlots; i++)
            {
                types[i] = reforgedBonuses[$"bonus{i + 1}Type"]?.Value<int>() ?? 0;
                values[i] = reforgedBonuses[$"bonus{i + 1}"]?.Value<int>() ?? 0;
                reforgedUtility += KeepReforgeService.GetUtility(property: types[i], value: values[i]);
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
            utility = Math.Round(reforgedUtility, 2);
        }

        public static JObject CreateStoredData(string id_nb, JObject source)
        {
            JObject stored = new()
            {
                ["id_nb"] = id_nb,
                ["reforged"] = true,
            };

            for (int i = 1; i <= BonusSlots; i++)
            {
                stored[$"bonus{i}Type"] = source[$"bonus{i}Type"]?.Value<int>() ?? 0;
                stored[$"bonus{i}"] = source[$"bonus{i}"]?.Value<int>() ?? 0;
            }

            return stored;
        }

        public static bool IsReforged(JObject data)
        {
            return data?["reforged"]?.Value<bool>() == true;
        }

        private static List<TemplateReforgeBonus> ReadTemplateBonuses(DbItemTemplate template)
        {
            List<TemplateReforgeBonus> bonuses = new(BonusSlots);
            Add(template.Bonus1Type, template.Bonus1);
            Add(template.Bonus2Type, template.Bonus2);
            Add(template.Bonus3Type, template.Bonus3);
            Add(template.Bonus4Type, template.Bonus4);
            Add(template.Bonus5Type, template.Bonus5);
            Add(template.Bonus6Type, template.Bonus6);
            Add(template.Bonus7Type, template.Bonus7);
            Add(template.Bonus8Type, template.Bonus8);
            Add(template.Bonus9Type, template.Bonus9);
            Add(template.Bonus10Type, template.Bonus10);
            return bonuses;

            void Add(int type, int value)
            {
                if (type > 0 && value > 0)
                    bonuses.Add(new TemplateReforgeBonus { type = type, value = value });
            }
        }
    }
}
