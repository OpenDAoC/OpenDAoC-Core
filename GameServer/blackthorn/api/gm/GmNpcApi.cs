using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using DOL.GS.Styles;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    internal static class GmNpcApi
    {
        private const int SearchLimit = 100;

        internal static bool IsGm(BTPlayer player) =>
            player?.Client?.Account != null &&
            player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM;

        internal static GameNPC GetSelectedNpc(BTPlayer player) =>
            player?.TargetObject as GameNPC;

        internal static GameNPC GetNpcById(string npcId)
        {
            if (string.IsNullOrWhiteSpace(npcId))
            {
                return null;
            }

            return WorldMgr.GetNPCByInternalID(npcId.Trim());
        }

        internal static object ToNpcDto(GameNPC npc)
        {
            if (npc == null)
            {
                return null;
            }

            return new
            {
                id = npc.InternalID,
                name = npc.Name,
                level = npc.Level,
                realm = npc.Realm.ToString(),
                region = npc.CurrentRegion?.Description ?? npc.CurrentRegionID.ToString(),
                zone = npc.CurrentZone?.Description ?? npc.CurrentRegion?.Description ?? string.Empty,
                model = npc.Model,
                guildName = npc.GuildName,
                packageId = npc.PackageID,
                flags = npc.Flags.ToString().Split(", ").Where(flag => !string.IsNullOrWhiteSpace(flag)).ToList(),
                stats = new
                {
                    strength = npc.Strength,
                    constitution = npc.Constitution,
                    dexterity = npc.Dexterity,
                    quickness = npc.Quickness,
                    intelligence = npc.Intelligence,
                    piety = npc.Piety,
                    empathy = npc.Empathy,
                    charisma = npc.Charisma
                },
                spells = (npc.Spells ?? new List<Spell>()).Select(spell => ToSpellDto(spell, null, null)).ToList(),
                styles = (npc.Styles ?? new List<Style>()).Select(ToStyleDto).ToList()
            };
        }

        internal static object ToSpellDto(Spell spell, DbLineXSpell lineSpell, DbSpellLine spellLine)
        {
            if (spell == null)
            {
                return null;
            }

            return new
            {
                id = spell.ID,
                id_nb = spell.ID.ToString(),
                name = spell.Name,
                level = lineSpell?.Level ?? spell.Level,
                icon = spell.Icon,
                iconLocation = spell.Icon,
                spec = spellLine?.Spec ?? "Mob Spells",
                line = spellLine?.Name ?? spellLine?.KeyName ?? "Mob Spells",
                lineKey = spellLine?.KeyName,
                classIdHint = spellLine?.ClassIDHint,
                type = spell.SpellType.ToString(),
                target = spell.Target.ToString(),
                damageType = spell.DamageTypeToString(),
                description = spell.Description
            };
        }

        internal static object ToStyleDto(Style style)
        {
            if (style == null)
            {
                return null;
            }

            string styleKey = GetStyleToken(style);
            return new
            {
                id = style.ID,
                id_nb = styleKey,
                classId = style.ClassID,
                name = style.Name,
                level = style.Level,
                icon = style.Icon,
                iconLocation = style.Icon,
                spec = style.Spec,
                type = "Style"
            };
        }

        internal static List<object> SearchSpells(string query)
        {
            string normalized = (query ?? string.Empty).Trim();
            if (normalized.Length < 2)
            {
                return new List<object>();
            }

            bool Matches(string value) =>
                !string.IsNullOrWhiteSpace(value) &&
                value.Contains(normalized, StringComparison.OrdinalIgnoreCase);

            List<SkillSpellSearchEntry> entries = BuildSpellSearchEntries();
            return entries
                .Where(entry =>
                    entry.Spell != null &&
                    (Matches(entry.Spell.Name) ||
                     Matches(entry.Spell.ID.ToString()) ||
                     Matches(entry.Spell.SpellType.ToString()) ||
                     Matches(entry.Spell.Target.ToString()) ||
                     Matches(entry.Spell.DamageTypeToString()) ||
                     Matches(entry.LineName) ||
                     Matches(entry.LineKey) ||
                     Matches(entry.Spec) ||
                     Matches(entry.ClassIdHint?.ToString()) ||
                     entry.ClassNames.Any(Matches)))
                .OrderBy(entry => entry.LineName ?? entry.LineKey ?? string.Empty)
                .ThenBy(entry => entry.Spell.Level)
                .ThenBy(entry => entry.Spell.Name)
                .Take(SearchLimit)
                .Select(entry => new
                {
                    id = entry.Spell.ID,
                    id_nb = entry.Spell.ID.ToString(),
                    name = entry.Spell.Name,
                    level = entry.Spell.Level,
                    icon = entry.Spell.Icon,
                    iconLocation = entry.Spell.Icon,
                    spec = entry.Spec ?? entry.LineKey ?? "Mob Spells",
                    line = entry.LineName ?? entry.LineKey ?? "Mob Spells",
                    lineKey = entry.LineKey,
                    classIdHint = entry.ClassIdHint,
                    classNames = entry.ClassNames,
                    type = entry.Spell.SpellType.ToString(),
                    target = entry.Spell.Target.ToString(),
                    damageType = entry.Spell.DamageType.ToString(),
                    description = entry.Spell.Description
                })
                .Cast<object>()
                .ToList();
        }

        internal static List<object> SearchStyles(string query)
        {
            string normalized = (query ?? string.Empty).Trim();
            if (normalized.Length < 2)
            {
                return new List<object>();
            }

            return SkillBase.GetAllStyles()
                .Where(style =>
                    style != null &&
                    ((style.Name ?? string.Empty).Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
                     (style.Spec ?? string.Empty).Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
                     style.OpeningRequirementValue.ToString().Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
                     style.ID.ToString().Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
                     style.ClassID.ToString().Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
                     GetClassName(style.ClassID).Contains(normalized, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(style => style.Spec)
                .ThenBy(style => style.Level)
                .ThenBy(style => style.Name)
                .Take(SearchLimit)
                .Select(style => new
                {
                    id = style.ID,
                    id_nb = $"{style.ID}|{style.ClassID}",
                    classId = style.ClassID,
                    className = GetClassName(style.ClassID),
                    name = style.Name,
                    level = style.Level,
                    icon = style.Icon,
                    iconLocation = style.Icon,
                    spec = style.Spec,
                    type = "Style",
                    opening = style.OpeningRequirementValue,
                    growthRate = style.GrowthRate
                })
                .Cast<object>()
                .ToList();
        }

        private static List<SkillSpellSearchEntry> BuildSpellSearchEntries()
        {
            Dictionary<string, SpellLine> linesByKey = SkillBase.GetAllSpellLines()
                .Where(line => !string.IsNullOrWhiteSpace(line.KeyName))
                .GroupBy(line => line.KeyName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            Dictionary<string, HashSet<int>> classHintsByLine = BuildClassHintsBySpellLine();
            Dictionary<int, SkillSpellSearchEntry> entriesBySpellId = new();

            foreach (SpellLine line in linesByKey.Values)
            {
                List<Spell> lineSpells = SkillBase.GetSpellList(line.KeyName);
                classHintsByLine.TryGetValue(line.KeyName, out HashSet<int> classHints);

                foreach (Spell spell in lineSpells)
                {
                    if (spell == null || entriesBySpellId.ContainsKey(spell.ID))
                    {
                        continue;
                    }

                    int? classIdHint = classHints?.OrderBy(id => id).FirstOrDefault();
                    entriesBySpellId[spell.ID] = new SkillSpellSearchEntry
                    {
                        Spell = spell,
                        LineName = line.Name,
                        LineKey = line.KeyName,
                        Spec = line.Spec,
                        ClassIdHint = classIdHint > 0 ? classIdHint : null,
                        ClassNames = classHints?
                            .OrderBy(id => id)
                            .Select(GetClassName)
                            .Where(name => !string.IsNullOrWhiteSpace(name))
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList() ?? new List<string>()
                    };
                }
            }

            foreach (Spell spell in SkillBase.GetAllSpells())
            {
                if (spell != null && !entriesBySpellId.ContainsKey(spell.ID))
                {
                    entriesBySpellId[spell.ID] = new SkillSpellSearchEntry
                    {
                        Spell = spell,
                        LineName = "Mob Spells",
                        LineKey = GlobalSpellsLines.Mob_Spells,
                        Spec = GlobalSpellsLines.Mob_Spells,
                        ClassNames = new List<string>()
                    };
                }
            }

            return entriesBySpellId.Values.ToList();
        }

        private static Dictionary<string, HashSet<int>> BuildClassHintsBySpellLine()
        {
            Dictionary<string, HashSet<int>> classHintsByLine = new(StringComparer.OrdinalIgnoreCase);

            foreach (eCharacterClass classValue in Enum.GetValues(typeof(eCharacterClass)))
            {
                int classId = (int)classValue;
                if (classId <= 0)
                {
                    continue;
                }

                foreach (Specialization spec in SkillBase.GetSpecializationCareer(classId).Keys)
                {
                    foreach (Tuple<SpellLine, int> lineConstraint in SkillBase.GetSpecsSpellLines(spec.KeyName))
                    {
                        SpellLine line = lineConstraint.Item1;
                        if (line == null || string.IsNullOrWhiteSpace(line.KeyName))
                        {
                            continue;
                        }

                        int hint = lineConstraint.Item2 > 0 ? lineConstraint.Item2 : classId;
                        if (!classHintsByLine.TryGetValue(line.KeyName, out HashSet<int> classHints))
                        {
                            classHints = new HashSet<int>();
                            classHintsByLine[line.KeyName] = classHints;
                        }

                        classHints.Add(hint);
                    }
                }
            }

            return classHintsByLine;
        }

        private static string GetClassName(int classId)
        {
            if (classId <= 0)
            {
                return string.Empty;
            }

            ICharacterClass characterClass = ScriptMgr.FindCharacterClass(classId);
            return characterClass?.Name ?? ((eCharacterClass)classId).ToString();
        }

        internal static GmNpcAbilityResult AddSpell(string npcId, string abilityId)
        {
            GameNPC npc = GetNpcById(npcId);
            if (npc == null)
            {
                return GmNpcAbilityResult.Fail("GameNPC not found.");
            }

            if (!int.TryParse(abilityId, out int spellId))
            {
                return GmNpcAbilityResult.Fail("Invalid spell id.");
            }

            Spell spell = SkillBase.GetSpellByID(spellId);
            if (spell == null)
            {
                return GmNpcAbilityResult.Fail("Spell not found.");
            }

            if (!TryGetTemplateRow(npc, out DbNpcTemplate template, out string error))
            {
                return GmNpcAbilityResult.Fail(error);
            }

            string token = spellId.ToString();
            if (!TryAddTemplateToken(template.Spells, token, out string updatedValue))
            {
                return GmNpcAbilityResult.Fail($"This NPC template already has spell {token}.");
            }

            template.Spells = updatedValue;
            SaveTemplateAndRefreshNpc(npc, template);

            return new GmNpcAbilityResult
            {
                success = true,
                npc = ToNpcDto(npc)
            };
        }

        internal static GmNpcAbilityResult RemoveSpell(string npcId, string abilityId)
        {
            GameNPC npc = GetNpcById(npcId);
            if (npc == null) return GmNpcAbilityResult.Fail("GameNPC not found.");
            if (!int.TryParse(abilityId, out int spellId)) return GmNpcAbilityResult.Fail("Invalid spell id.");

            if (!TryGetTemplateRow(npc, out DbNpcTemplate template, out string error))
            {
                return GmNpcAbilityResult.Fail(error);
            }

            string token = spellId.ToString();
            if (!TryRemoveTemplateToken(template.Spells, token, out string updatedValue))
            {
                return GmNpcAbilityResult.Fail($"This NPC template does not have spell {token}.");
            }

            template.Spells = updatedValue;
            SaveTemplateAndRefreshNpc(npc, template);

            return new GmNpcAbilityResult { success = true, npc = ToNpcDto(npc) };
        }

        internal static GmNpcAbilityResult RemoveStyle(string npcId, string abilityId)
        {
            GameNPC npc = GetNpcById(npcId);
            if (npc == null) return GmNpcAbilityResult.Fail("GameNPC not found.");
            if (!TryParseStyleToken(abilityId, out int styleId, out int classId)) return GmNpcAbilityResult.Fail("Invalid style id.");

            if (!TryGetTemplateRow(npc, out DbNpcTemplate template, out string error))
            {
                return GmNpcAbilityResult.Fail(error);
            }

            string token = $"{styleId}|{classId}";
            if (!TryRemoveTemplateToken(template.Styles, token, out string updatedValue))
            {
                return GmNpcAbilityResult.Fail($"This NPC template does not have style {token}.");
            }

            template.Styles = updatedValue;
            SaveTemplateAndRefreshNpc(npc, template);

            return new GmNpcAbilityResult { success = true, npc = ToNpcDto(npc) };
        }

        internal static GmNpcAbilityResult AddStyle(string npcId, string abilityId)
        {
            GameNPC npc = GetNpcById(npcId);
            if (npc == null)
            {
                return GmNpcAbilityResult.Fail("GameNPC not found.");
            }

            if (!TryParseStyleToken(abilityId, out int styleId, out int classId))
            {
                return GmNpcAbilityResult.Fail("Invalid style id.");
            }

            Style style = SkillBase.GetStyleByID(styleId, classId) ?? SkillBase.GetStyleByInternalID(styleId);
            if (style == null)
            {
                return GmNpcAbilityResult.Fail("Style not found.");
            }

            if (!TryGetTemplateRow(npc, out DbNpcTemplate template, out string error))
            {
                return GmNpcAbilityResult.Fail(error);
            }

            string token = GetStyleToken(style);
            if (!TryAddTemplateToken(template.Styles, token, out string updatedValue))
            {
                return GmNpcAbilityResult.Fail($"This NPC template already has style {token}.");
            }

            template.Styles = updatedValue;
            SaveTemplateAndRefreshNpc(npc, template);

            return new GmNpcAbilityResult
            {
                success = true,
                npc = ToNpcDto(npc)
            };
        }

        private static bool TryGetTemplateRow(GameNPC npc, out DbNpcTemplate template, out string error)
        {
            template = null;
            error = null;

            if (npc?.NPCTemplate == null || npc.NPCTemplate.TemplateId <= 0)
            {
                error = "The selected NPC does not have an NPC template.";
                return false;
            }

            template = GameServer.Database.SelectObject<DbNpcTemplate>(DB.Column(nameof(DbNpcTemplate.TemplateId)).IsEqualTo(npc.NPCTemplate.TemplateId));
            if (template == null)
            {
                error = $"NPC template {npc.NPCTemplate.TemplateId} was not found in the database.";
                return false;
            }

            return true;
        }

        private static List<string> ParseTemplateTokens(string value) =>
            (value ?? string.Empty)
                .Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(token => token.Trim())
                .Where(token => token.Length > 0)
                .ToList();

        private static bool TryAddTemplateToken(string currentValue, string token, out string updatedValue)
        {
            List<string> tokens = ParseTemplateTokens(currentValue);
            if (tokens.Any(existing => string.Equals(existing, token, StringComparison.OrdinalIgnoreCase)))
            {
                updatedValue = currentValue ?? string.Empty;
                return false;
            }

            tokens.Add(token);
            updatedValue = string.Join(";", tokens);
            return true;
        }

        private static bool TryRemoveTemplateToken(string currentValue, string token, out string updatedValue)
        {
            List<string> tokens = ParseTemplateTokens(currentValue);
            int removed = tokens.RemoveAll(existing => string.Equals(existing, token, StringComparison.OrdinalIgnoreCase));
            updatedValue = string.Join(";", tokens);
            return removed > 0;
        }

        private static void SaveTemplateAndRefreshNpc(GameNPC npc, DbNpcTemplate template)
        {
            GameServer.Database.SaveObject(template);
            GameServer.Database.UpdateInCache<DbNpcTemplate>(template.ObjectId);
            npc.LoadTemplate(npc.NPCTemplate, true);
        }

        private static string GetStyleToken(Style style) => $"{style.ID}|{style.ClassID}";

        private static bool TryParseStyleToken(string abilityId, out int styleId, out int classId)
        {
            styleId = 0;
            classId = 0;

            string[] parts = (abilityId ?? string.Empty)
                .Split(new[] { '|', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);

            if (parts.Length < 1 || !int.TryParse(parts[0], out styleId))
            {
                return false;
            }

            return parts.Length < 2 || int.TryParse(parts[1], out classId);
        }

        internal static async Task<T> ReadDto<T>(HttpContext context)
        {
            using var reader = new StreamReader(context.Request.Body);
            string body = await reader.ReadToEndAsync();
            return JsonConvert.DeserializeObject<T>(body);
        }
    }

    public class GmNpcAbilityRequest
    {
        public string npcId { get; set; }
        public string abilityId { get; set; }
    }

    internal class SkillSpellSearchEntry
    {
        public Spell Spell { get; set; }
        public string LineName { get; set; }
        public string LineKey { get; set; }
        public string Spec { get; set; }
        public int? ClassIdHint { get; set; }
        public List<string> ClassNames { get; set; } = new();
    }

    public class GmNpcAbilityResult
    {
        public bool success { get; set; }
        public string error { get; set; }
        public object npc { get; set; }

        public static GmNpcAbilityResult Fail(string error)
        {
            return new GmNpcAbilityResult
            {
                success = false,
                error = error
            };
        }
    }

    [APIRoute(APIMethod.GET, "/gm/npc/selected", "Get selected GM GameNPC")]
    public class GetSelectedGmNpc : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted) return;

            if (!GmNpcApi.IsGm(Player))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "GM privileges required." });
                return;
            }

            TaskCompletionSource<object> npcTask = new();
            GameLoopService.Instance.Post(static state =>
            {
                var (player, npcTask) = state;
                npcTask.SetResult(GmNpcApi.ToNpcDto(GmNpcApi.GetSelectedNpc(player)));
            }, (Player, npcTask));

            object npc = await npcTask.Task;
            await c.Response.WriteAsJsonAsync(new
            {
                success = npc != null,
                npc,
                error = npc == null ? "No selected GameNPC was found." : string.Empty
            });
        }
    }

    [APIRoute(APIMethod.GET, "/gm/npc/get", "Get GM GameNPC by id")]
    public class GetGmNpc : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted) return;

            if (!GmNpcApi.IsGm(Player))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "GM privileges required." });
                return;
            }

            string npcId = c.Request.Query["npcId"];
            TaskCompletionSource<object> npcTask = new();
            GameLoopService.Instance.Post(static state =>
            {
                var (npcId, npcTask) = state;
                npcTask.SetResult(GmNpcApi.ToNpcDto(GmNpcApi.GetNpcById(npcId)));
            }, (npcId, npcTask));

            object npc = await npcTask.Task;
            await c.Response.WriteAsJsonAsync(new
            {
                success = npc != null,
                npc,
                error = npc == null ? "GameNPC not found." : string.Empty
            });
        }
    }

    [APIRoute(APIMethod.GET, "/gm/npc/spells/search", "Search GM NPC spells")]
    public class SearchGmNpcSpells : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted) return;

            if (!GmNpcApi.IsGm(Player))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "GM privileges required." });
                return;
            }

            string query = c.Request.Query["query"];
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                results = GmNpcApi.SearchSpells(query)
            });
        }
    }

    [APIRoute(APIMethod.GET, "/gm/npc/styles/search", "Search GM NPC styles")]
    public class SearchGmNpcStyles : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted) return;

            if (!GmNpcApi.IsGm(Player))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "GM privileges required." });
                return;
            }

            string query = c.Request.Query["query"];
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                results = GmNpcApi.SearchStyles(query)
            });
        }
    }

    [APIRoute(APIMethod.POST, "/gm/npc/spells/add", "Add spell to GM NPC")]
    public class AddGmNpcSpell : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted) return;

            if (!GmNpcApi.IsGm(Player))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "GM privileges required." });
                return;
            }

            GmNpcAbilityRequest dto = await GmNpcApi.ReadDto<GmNpcAbilityRequest>(c);
            TaskCompletionSource<GmNpcAbilityResult> addTask = new();
            GameLoopService.Instance.Post(static state =>
            {
                var (dto, addTask) = state;
                addTask.SetResult(GmNpcApi.AddSpell(dto?.npcId, dto?.abilityId));
            }, (dto, addTask));

            await c.Response.WriteAsJsonAsync(await addTask.Task);
        }
    }

    [APIRoute(APIMethod.POST, "/gm/npc/styles/add", "Add style to GM NPC")]
    public class AddGmNpcStyle : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted) return;

            if (!GmNpcApi.IsGm(Player))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "GM privileges required." });
                return;
            }

            GmNpcAbilityRequest dto = await GmNpcApi.ReadDto<GmNpcAbilityRequest>(c);
            TaskCompletionSource<GmNpcAbilityResult> addTask = new();
            GameLoopService.Instance.Post(static state =>
            {
                var (dto, addTask) = state;
                addTask.SetResult(GmNpcApi.AddStyle(dto?.npcId, dto?.abilityId));
            }, (dto, addTask));

            await c.Response.WriteAsJsonAsync(await addTask.Task);
        }
    }

    [APIRoute(APIMethod.POST, "/gm/npc/spells/remove", "Remove spell from GM NPC")]
    public class RemoveGmNpcSpell : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted) return;

            if (!GmNpcApi.IsGm(Player))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "GM privileges required." });
                return;
            }

            GmNpcAbilityRequest dto = await GmNpcApi.ReadDto<GmNpcAbilityRequest>(c);
            TaskCompletionSource<GmNpcAbilityResult> removeTask = new();
            GameLoopService.Instance.Post(static state =>
            {
                var (dto, removeTask) = state;
                removeTask.SetResult(GmNpcApi.RemoveSpell(dto?.npcId, dto?.abilityId));
            }, (dto, removeTask));

            await c.Response.WriteAsJsonAsync(await removeTask.Task);
        }
    }

    [APIRoute(APIMethod.POST, "/gm/npc/styles/remove", "Remove style from GM NPC")]
    public class RemoveGmNpcStyle : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted) return;

            if (!GmNpcApi.IsGm(Player))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "GM privileges required." });
                return;
            }

            GmNpcAbilityRequest dto = await GmNpcApi.ReadDto<GmNpcAbilityRequest>(c);
            TaskCompletionSource<GmNpcAbilityResult> removeTask = new();
            GameLoopService.Instance.Post(static state =>
            {
                var (dto, removeTask) = state;
                removeTask.SetResult(GmNpcApi.RemoveStyle(dto?.npcId, dto?.abilityId));
            }, (dto, removeTask));

            await c.Response.WriteAsJsonAsync(await removeTask.Task);
        }
    }
}
