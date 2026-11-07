using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Spells;
using DOL.GS.Styles;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    // The Character window's Skills tab tooltips: the delve text the game's own Styles / Spells / Abilities pages show
    // (DetailDisplayHandler cases 6, 2 and 8), for a skill the player has.
    // ?kind=style|spell|ability&id=N, and &line=<spell line key> for a spell.
    [APIRoute(APIMethod.GET, "/skill-delve", "Get the delve text of one of the player's styles, spells or abilities")]
    public class GetSkillDelve : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            BTPlayer player = Player;
            if (player == null)
                return;

            string kind = c.Request.Query["kind"].ToString().ToLowerInvariant();
            int.TryParse(c.Request.Query["id"].ToString(), out int id);
            string line = c.Request.Query["line"].ToString();

            TaskCompletionSource<object> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
            GameLoopService.Instance.Post(static state =>
            {
                var (player, kind, id, line, done) = state;
                try
                {
                    List<string> lines = new();
                    string name = null;
                    switch (kind)
                    {
                        case "style":
                        {
                            Style style = player.styleComponent.GetStyleList().OfType<Style>().FirstOrDefault(s => s.ID == id);
                            if (style != null)
                            {
                                name = style.Name;
                                player.styleComponent.DelveWeaponStyle(lines, style);
                            }
                            break;
                        }
                        case "spell":
                        {
                            (Spell spell, SpellLine spellLine) = FindSpell(player, id, line);
                            if (spell != null)
                            {
                                name = spell.Name;
                                if (!player.DelveSpell(lines, spell, spellLine))
                                {
                                    ISpellHandler handler = ScriptMgr.CreateSpellHandler(player, spell, spellLine);
                                    if (handler != null)
                                        lines.AddRange(handler.DelveInfo);
                                }
                            }
                            break;
                        }
                        case "ability":
                        {
                            Ability ability = player.GetAllUsableSkills(false).Select(t => t.Item1).OfType<Ability>().FirstOrDefault(a => a.ID == id);
                            if (ability != null)
                            {
                                name = ability.Name;
                                lines.AddRange(ability.DelveInfo);
                            }
                            break;
                        }
                    }

                    done.SetResult(name == null
                        ? new { success = false, error = "You do not have that skill." }
                        : new { success = true, name, lines = lines.Where(l => l != null).ToList() });
                }
                catch
                {
                    done.SetResult(new { success = false, error = "Could not read the skill." });
                }
            }, (player, kind, id, line, done));

            await c.Response.WriteAsJsonAsync(await done.Task);
            taskCompletionSource.SetResult();
        }

        private static (Spell, SpellLine) FindSpell(BTPlayer player, int id, string lineKey)
        {
            foreach (var (spellLine, skills) in player.GetAllUsableListSpells(false))
            {
                if (!string.IsNullOrEmpty(lineKey) && spellLine.KeyName != lineKey)
                    continue;
                Spell spell = skills.OfType<Spell>().FirstOrDefault(s => s.ID == id);
                if (spell != null)
                    return (spell, spellLine);
            }
            foreach (var (skill, owner) in player.GetAllUsableSkills(false))
            {
                if (skill is Spell spell && spell.ID == id && owner is SpellLine spellLine
                    && (string.IsNullOrEmpty(lineKey) || spellLine.KeyName == lineKey))
                    return (spell, spellLine);
            }
            return (null, null);
        }
    }
}
