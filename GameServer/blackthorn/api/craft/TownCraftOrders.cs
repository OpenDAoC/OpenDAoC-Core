using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Blackthorn.GS;
using BlackthornLauncher;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Keeps;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    public sealed class TownCraftOrdersRequestDto
    {
        public string targetNpcId { get; set; }
        public string npcId { get; set; }
        public int? requiredCraftSkill { get; set; }
    }

    [APIRoute(APIMethod.POST, "/craft/town-orders", "Get nearby town craft orders")]
    public sealed class TownCraftOrders : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using StreamReader reader = new(c.Request.Body);
            TownCraftOrdersRequestDto dto = JsonConvert.DeserializeObject<TownCraftOrdersRequestDto>(await reader.ReadToEndAsync()) ?? new TownCraftOrdersRequestDto();

            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no auth"
                });
                return;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            }

            eCraftingSkill? selectedCraftSkill = GetSelectedCraftSkill(dto);
            NPCArea_TownInfluence townController = QuestGenTimer.FindTownInfluenceController(player.CurrentRegionID, player.X, player.Y, player.Z);
            bool isCapitalCity = player.CurrentRegion?.IsCapitalCity == true;
            bool inTown = isCapitalCity || townController != null;
            string townName = townController?.Name
                ?? (isCapitalCity ? player.CurrentRegion?.Description : null)
                ?? "this town";
            string highCraftReferralMessage = GetHighCraftReferralMessage(player, selectedCraftSkill);

            List<GameNPC.TownNpcCraftOrderSummary> npcs = new();
            if (inTown && string.IsNullOrEmpty(highCraftReferralMessage))
            {
                foreach (GameNPC npc in player.GetNPCsInRadius(GameNPC.TownCraftPromptRange))
                {
                    if (npc == null
                        || npc.ObjectState != GameObject.eObjectState.Active
                        || !npc.IsAlive
                        || npc is GameKeepGuard
                        || GameServer.ServerRules.IsAllowedToAttack(player, npc, true))
                    {
                        continue;
                    }

                    GameNPC.TownNpcCraftOrderSummary summary = npc.GetTownCraftOrderSummaryFor(player, selectedCraftSkill);
                    if (summary == null)
                        continue;

                    if (summary.isHighCraftReferral || summary.needs == null || summary.needs.Count == 0)
                        continue;

                    summary.distance = player.GetDistanceTo(npc);
                    summary.isFocused = IsFocused(summary, dto.targetNpcId ?? dto.npcId, npc);
                    npcs.Add(summary);
                }
            }

            npcs = npcs
                .OrderByDescending(npc => npc.isFocused)
                .ThenBy(npc => npc.distance)
                .ThenBy(npc => npc.npcName)
                .ToList();

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                inTown,
                townName,
                searchRadius = GameNPC.TownCraftPromptRange,
                highCraftReferralMessage,
                npcs
            });
        }

        private static eCraftingSkill? GetSelectedCraftSkill(TownCraftOrdersRequestDto dto)
        {
            if (dto?.requiredCraftSkill == null)
                return null;

            eCraftingSkill skill = (eCraftingSkill)dto.requiredCraftSkill.Value;
            return skill is eCraftingSkill.WeaponCrafting
                or eCraftingSkill.ArmorCrafting
                or eCraftingSkill.Fletching
                or eCraftingSkill.Alchemy
                or eCraftingSkill.SpellCrafting
                or eCraftingSkill.Tailoring
                ? skill
                : null;
        }

        private static string GetHighCraftReferralMessage(GamePlayer player, eCraftingSkill? selectedCraftSkill)
        {
            if (!GuardSupplyService.IsEnabled || player == null || !selectedCraftSkill.HasValue)
                return null;

            if (player.GetCraftingSkillValue(selectedCraftSkill.Value) < GuardSupplyService.KeepCraftRequirement)
                return null;

            return $"Your {GuardSupplyService.GetCraftSkillDisplayName(selectedCraftSkill.Value)} is ready for keep work. Town orders are for lower-grade supplies; visit a keep guard for stronger requests.";
        }

        private static bool IsFocused(GameNPC.TownNpcCraftOrderSummary summary, string targetNpcId, GameNPC npc)
        {
            if (summary == null || string.IsNullOrWhiteSpace(targetNpcId))
                return false;

            return string.Equals(summary.npcId, targetNpcId, System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(npc?.InternalID, targetNpcId, System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(npc?.ObjectID.ToString(), targetNpcId, System.StringComparison.OrdinalIgnoreCase);
        }
    }
}
