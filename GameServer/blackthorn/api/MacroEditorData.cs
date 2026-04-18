using System.Linq;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Styles;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/macros/editor-data", "Get macro editor catalog", runOnGameLoop: true)]
    public class GetMacroEditorData : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            await c.Response.WriteAsJsonAsync(MacroEditorDataSerializer.Serialize(Player));
        }
    }

    internal static class MacroEditorDataSerializer
    {
        public static object Serialize(BTPlayer player)
        {
            var spellSnapshot = player.GetAllUsableListSpells(true);
            var skillSnapshot = player.GetAllUsableSkills(true);
            var activeSpecId = player.SpecIdBeforeSwitching;

            var spells = spellSnapshot
                .SelectMany(tuple => tuple.Item2.OfType<Spell>().Select(spell => new MacroEditorSkillDto
                {
                    id = spell.ID,
                    name = spell.Name,
                    icon = spell.Icon,
                    level = spell.Level,
                    lineKey = tuple.Item1.KeyName,
                    lineName = tuple.Item1.Name,
                    category = tuple.Item1.Spec
                }))
                .GroupBy(spell => new { spell.id, spell.lineKey })
                .Select(group => group.First())
                .OrderBy(spell => spell.name)
                .ThenBy(spell => spell.lineName)
                .ToList();

            var abilities = skillSnapshot
                .Where(tuple => tuple.Item1 is Ability)
                .Select(tuple => tuple.Item1 as Ability)
                .Where(ability => ability != null)
                .Select(ability => new MacroEditorSkillDto
                {
                    id = ability.ID,
                    name = ability.Name,
                    icon = ability.Icon,
                    level = ability.Level,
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
                    level = style.SpecLevelRequirement,
                    category = style.Spec
                })
                .GroupBy(style => style.id)
                .Select(group => group.First())
                .OrderBy(style => style.name)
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
                        command = macro.Command,
                        dirty = macro.Dirty
                    })
                    .ToList(),
                abilities,
                spells,
                styles
            };
        }
    }

    internal class MacroEditorSkillDto
    {
        public int id { get; set; }
        public string name { get; set; }
        public int icon { get; set; }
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
        public string command { get; set; }
        public bool dirty { get; set; }
    }
}