using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/loot-roll/choice", "Choose Roll or Pass for an active group loot roll")]
    public class ChooseLootRoll : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);

            if (c.Response.HasStarted || Player is not BTPlayer player)
                return;

            using var reader = new StreamReader(c.Request.Body);
            string body = await reader.ReadToEndAsync();
            LootRollChoiceDto dto = JsonConvert.DeserializeObject<LootRollChoiceDto>(body);

            if (dto == null || string.IsNullOrWhiteSpace(dto.rollId) || string.IsNullOrWhiteSpace(dto.choice))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid loot roll choice" });
                return;
            }

            if (!GroupLootRollService.TrySubmitChoice(player, dto.rollId, dto.choice, out string error, out LootRollPlayerState state))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error, roll = state });
                return;
            }

            await c.Response.WriteAsJsonAsync(new { success = true, roll = state });
        }
    }

    [APIRoute(APIMethod.GET, "/loot-roll/active", "Get active group loot rolls for the current player")]
    public class GetActiveLootRolls : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);

            if (c.Response.HasStarted || Player is not BTPlayer player)
                return;

            await c.Response.WriteAsJsonAsync(GroupLootRollService.BuildWindowStateForPlayer(player));
        }
    }

    [APIRoute(APIMethod.POST, "/loot-roll/settings", "Update the group/battlegroup loot roll settings from the BTUI settings window")]
    public class UpdateLootRollSettings : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);

            if (c.Response.HasStarted || Player is not BTPlayer player)
                return;

            using var reader = new StreamReader(c.Request.Body);
            string body = await reader.ReadToEndAsync();
            LootRollSettingsDto dto = JsonConvert.DeserializeObject<LootRollSettingsDto>(body);

            if (dto == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid loot roll settings" });
                return;
            }

            // Every setting runs through the same verify-and-apply path as the /lootroll command handlers,
            // which is also where leadership is enforced. Null fields are left unchanged; a negative level
            // resets the override to the mode default.
            List<string> errors = new();

            if (!string.IsNullOrWhiteSpace(dto.mode))
            {
                if (!GroupLootRollService.TryParseMode(dto.mode, out LootRollMode mode))
                    errors.Add("Choose raid, needgreed, or treasurer.");
                else if (!GroupLootRollService.TrySetMode(player, mode, out string modeError))
                    errors.Add(modeError);
            }

            if (dto.timer.HasValue && !GroupLootRollService.TrySetTimerSeconds(player, dto.timer.Value, out string timerError))
                errors.Add(timerError);

            if (dto.maxRolls.HasValue && !GroupLootRollService.TrySetMaxRolls(player, dto.maxRolls.Value, out string maxRollsError))
                errors.Add(maxRollsError);

            if (dto.level.HasValue)
            {
                int? level = dto.level.Value < 0 ? null : dto.level.Value;
                if (!GroupLootRollService.TrySetMinimumLevel(player, level, out string levelError))
                    errors.Add(levelError);
            }

            if (dto.minUtility.HasValue && !GroupLootRollService.TrySetMinUtility(player, dto.minUtility.Value, out string minUtilityError))
                errors.Add(minUtilityError);

            await c.Response.WriteAsJsonAsync(new
            {
                success = errors.Count == 0,
                errors,
                state = GroupLootRollService.BuildWindowStateForPlayer(player)
            });
        }
    }

    internal class LootRollChoiceDto
    {
        public string rollId { get; set; }
        public string choice { get; set; }
    }

    internal class LootRollSettingsDto
    {
        // "raid" | "needgreed" | "treasurer"; null/empty leaves the mode unchanged.
        public string mode { get; set; }

        // Null leaves the setting unchanged.
        public int? timer { get; set; }
        public int? maxRolls { get; set; }

        // Null leaves the level unchanged; a negative value resets the override to the mode default.
        public int? level { get; set; }

        // Minimum item utility for Raid rolls. Null leaves it unchanged.
        public int? minUtility { get; set; }
    }
}
