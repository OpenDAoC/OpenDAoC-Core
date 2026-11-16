using System.Collections.Generic;
using System.Linq;
using System.Text;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&bolster",
        ePrivLevel.Admin,
        "Inspect bolster state and spell upgrades.",
        "/bolster spells - Show your current spells and their bolster upgrades"
        )]
    public class BolsterCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player is not GamePlayer player)
                return;

            if (args.Length < 2 || !args[1].Equals("spells", System.StringComparison.OrdinalIgnoreCase))
            {
                DisplaySyntax(client);
                return;
            }

            int page = 1;
            if (args.Length >= 3 && (!int.TryParse(args[2], out page) || page < 1))
            {
                player.Out.SendMessage("Usage: /bolster spells [page]", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            ShowSpellUpgrades(player, page);
        }

        private static void ShowSpellUpgrades(GamePlayer player, int page)
        {
            const int pageSize = 10;
            Dictionary<int, Spell> spellMap = player.BolsterSpellMap?.ToDictionary(kvp => kvp.Key, kvp => kvp.Value) ?? new Dictionary<int, Spell>();
            List<BolsterSpellReportRow> rows = GetCurrentSpellRows(player, spellMap);

            if (rows.Count == 0)
            {
                player.Out.SendMessage("You do not currently have any usable spells to report.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            int upgradedCount = rows.Count(row => row.IsUpgraded);
            int pageCount = (rows.Count + pageSize - 1) / pageSize;
            if (page > pageCount)
                page = pageCount;

            List<BolsterSpellReportRow> pageRows = rows
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            StringBuilder report = new();
            report.AppendLine($"Bolster spell upgrades for {player.Name}");
            report.AppendLine($"Level: {player.Level} -> {player.LevelToUse} ({player.BolsterType})");
            report.AppendLine($"Spells: {rows.Count}; upgraded: {upgradedCount}; page {page}/{pageCount}");
            if (pageCount > 1)
                report.AppendLine($"Use /bolster spells <page> to view another page.");
            report.AppendLine();

            string currentLine = null;
            foreach (BolsterSpellReportRow row in pageRows)
            {
                if (currentLine != row.LineName)
                {
                    currentLine = row.LineName;
                    report.AppendLine(currentLine);
                }

                report.AppendLine(row.IsUpgraded
                    ? $"  {row.Spell.Name} [ID {row.Spell.ID}, Lv {row.Spell.Level}] -> {row.UpgradedSpell.Name} [ID {row.UpgradedSpell.ID}, Lv {row.UpgradedSpell.Level}]"
                    : row.Granted
                        ? $"  {row.Spell.Name} [ID {row.Spell.ID}, Lv {row.Spell.Level}] (granted by bolster)"
                        : $"  {row.Spell.Name} [ID {row.Spell.ID}, Lv {row.Spell.Level}] -> no upgrade");
            }

            player.Out.SendMessage(report.ToString(), eChatType.CT_Staff, eChatLoc.CL_PopupWindow);
        }

        private static List<BolsterSpellReportRow> GetCurrentSpellRows(GamePlayer player, Dictionary<int, Spell> spellMap)
        {
            Dictionary<int, BolsterSpellReportRow> rowsBySpellId = new();

            foreach ((SpellLine line, List<Skill> skills) in player.GetAllUsableListSpells(true))
            {
                foreach (Skill skill in skills)
                {
                    if (skill is Spell spell)
                        TryAddRow(player, rowsBySpellId, line, spell, spellMap);
                }
            }

            foreach ((Skill skill, Skill lineSkill) in player.GetAllUsableSkills(true))
            {
                if (skill is Spell spell && lineSkill is SpellLine line)
                    TryAddRow(player, rowsBySpellId, line, spell, spellMap);
            }

            return rowsBySpellId.Values
                .OrderBy(row => row.LineName)
                .ThenBy(row => row.Spell.Level)
                .ThenBy(row => row.Spell.Name)
                .ThenBy(row => row.Spell.ID)
                .ToList();
        }

        private static void TryAddRow(GamePlayer player, Dictionary<int, BolsterSpellReportRow> rowsBySpellId, SpellLine line, Spell spell, Dictionary<int, Spell> spellMap)
        {
            if (rowsBySpellId.ContainsKey(spell.ID))
                return;

            spellMap.TryGetValue(spell.ID, out Spell upgradedSpell);
            rowsBySpellId.Add(spell.ID, new BolsterSpellReportRow(line.Name, spell, upgradedSpell, BolsterSkills.IsGranted(player, spell, line)));
        }

        private sealed record BolsterSpellReportRow(string LineName, Spell Spell, Spell UpgradedSpell, bool Granted)
        {
            public bool IsUpgraded => UpgradedSpell != null && UpgradedSpell.ID != Spell.ID;
        }
    }
}
