using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.RealmAbilities;
using DOL.GS.Styles;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/macros/editor-data", "Get macro editor catalog")]
    public class GetMacroEditorData : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            try
            {
                await c.Response.WriteAsJsonAsync(MacroEditorDataSerializer.Serialize(Player));
            }
            catch (Exception ex)
            {
                log.Error("MacroEditorData: failed to serialize", ex);
                if (!c.Response.HasStarted)
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Failed to load macro data" });
            }
        }
    }

    internal static class MacroEditorDataSerializer
    {
        public static object Serialize(BTPlayer player)
        {
            var spellSnapshot = player.GetAllUsableListSpells(true);
            var skillSnapshot = player.GetAllUsableSkills(true);
            var activeSpecId = player.SpecIdBeforeSwitching;

            // List-caster spells (Wizard, Sorcerer, etc.) come from GetAllUsableListSpells.
            var spellsFromListLines = spellSnapshot
                .SelectMany(tuple => tuple.Item2.OfType<Spell>().Where(spell => spell is not MacroSpell).Select(spell => new MacroEditorSkillDto
                {
                    id = spell.ID,
                    name = spell.Name,
                    icon = spell.Icon,
                    iconKind = IconKind.Spell,
                    level = spell.Level,
                    lineKey = tuple.Item1.KeyName,
                    lineName = tuple.Item1.Name,
                    category = tuple.Item1.Spec
                }));

            // Hybrid-caster spells (Friar, Cleric, Druid, etc.) come from GetAllUsableSkills
            // where Item1 is a Spell and Item2 is a SpellLine (not a Specialization).
            var spellsFromHybridLines = skillSnapshot
                .Where(tuple => tuple.Item1 is Spell && tuple.Item1 is not MacroSpell && tuple.Item2 is SpellLine)
                .Select(tuple => (spell: (Spell)tuple.Item1, line: (SpellLine)tuple.Item2))
                .Select(t => new MacroEditorSkillDto
                {
                    id = t.spell.ID,
                    name = t.spell.Name,
                    icon = t.spell.Icon,
                    iconKind = IconKind.Spell,
                    level = t.spell.Level,
                    lineKey = t.line.KeyName,
                    lineName = t.line.Name,
                    category = t.line.Spec
                });

            var spells = spellsFromListLines
                .Concat(spellsFromHybridLines)
                .GroupBy(spell => new { spell.id, spell.lineKey })
                .Select(group => group.First())
                .OrderBy(spell => spell.name)
                .ThenBy(spell => spell.lineName)
                .ToList();

            var abilities = skillSnapshot
                .Select(tuple => tuple.Item1)
                .OfType<Ability>()
                .Where(ability => ability is TimedRealmAbility || SkillBase.GetAbilityActionHandler(ability.KeyName) != null)
                .Select(ability => new MacroEditorSkillDto
                {
                    id = ability.ID,
                    name = ability.Name,
                    icon = ability.Icon,
                    iconKind = IconKind.ForAbility(ability.Icon),
                    level = ability.Level,
                    lineKey = ability.KeyName,
                    category = ability.Spec
                })
                .GroupBy(ability => ability.id)
                .Select(group => group.First())
                .OrderBy(ability => ability.name)
                .ToList();

            var styles = player.styleComponent
                .GetStyleList()
                .OfType<Style>()
                .Select(style => new MacroEditorSkillDto
                {
                    id = style.ID,
                    name = style.Name,
                    icon = style.Icon,
                    iconKind = IconKind.Style,
                    level = style.SpecLevelRequirement,
                    category = style.Spec
                })
                .GroupBy(style => style.id)
                .Select(group => group.First())
                .OrderBy(style => style.name)
                .ToList();

            var charges = new List<MacroEditorChargeDto>();
            var chargeEffectsLine = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Effects);
            if (chargeEffectsLine != null)
            {
                var chargeItems = player.Inventory.EquippedItems
                    .Concat(player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                    .Where(item => item != null);
                foreach (var item in chargeItems)
                {
                    if (item == null) continue;
                    if (item.SpellID > 0)
                    {
                        var spell = SkillBase.FindSpell(item.SpellID, chargeEffectsLine);
                        if (spell != null)
                            charges.Add(new MacroEditorChargeDto
                            {
                                itemId = item.Id_nb,
                                chargeIndex = 1,
                                spellName = spell.Name,
                                icon = (int)spell.Icon,
                                iconKind = IconKind.Spell
                            });
                    }
                    if (item.SpellID1 > 0)
                    {
                        var spell = SkillBase.FindSpell(item.SpellID1, chargeEffectsLine);
                        if (spell != null)
                            charges.Add(new MacroEditorChargeDto
                            {
                                itemId = item.Id_nb,
                                chargeIndex = 2,
                                spellName = spell.Name,
                                icon = (int)spell.Icon,
                                iconKind = IconKind.Spell
                            });
                    }
                }
            }

            var items = player.Inventory.EquippedItems
                .Where(item => item != null)
                .Select(item => new MacroEditorItemDto
                {
                    id = item.Id_nb,
                    name = item.Name,
                    icon = item.Model,
                    iconKind = IconKind.Item
                })
                .ToList();

            return new
            {
                success = true,
                activeSpecId,
                macros = player.Macros
                    .OrderBy(macro => macro.CreationDate)
                    .Select(macro => new MacroEditorMacroDto
                    {
                        objectId = macro.ObjectId,
                        name = macro.Name,
                        icon = macro.Icon,
                        iconKind = IconKind.Spell,
                        command = macro.Command,
                        dirty = macro.Dirty
                    })
                    .ToList(),
                abilities,
                spells,
                styles,
                charges,
                items
            };
        }
    }

    internal class MacroEditorSkillDto
    {
        public int id { get; set; }
        public string name { get; set; }
        public int icon { get; set; }
        public string iconKind { get; set; }    // Which table `icon` is a row in; see IconKind.
        public int level { get; set; }
        public string lineKey { get; set; }
        public string lineName { get; set; }
        public string category { get; set; }
    }

    internal class MacroEditorMacroDto
    {
        public string objectId { get; set; }
        public string name { get; set; }
        public int icon { get; set; }
        public string iconKind { get; set; }
        public string command { get; set; }
        public bool dirty { get; set; }
    }

    internal class MacroEditorChargeDto
    {
        public string itemId { get; set; }
        public int chargeIndex { get; set; }
        public string spellName { get; set; }
        public int icon { get; set; }
        public string iconKind { get; set; }
    }

    internal class MacroEditorItemDto
    {
        public string id { get; set; }
        public string name { get; set; }
        public int icon { get; set; }
        public string iconKind { get; set; }
    }
}