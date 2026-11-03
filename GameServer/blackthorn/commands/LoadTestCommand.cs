using DOL.GS.PacketHandler;
using System.Collections.Generic;

namespace DOL.GS.Commands
{
    [Cmd(
        "&loadtest",
        ePrivLevel.Admin,
        "Load-test helpers.",
        "/loadtest effect - Apply a damaging load-test effect to every player for a random 5-20 seconds",
        "/loadtest heal - Apply a healing load-test effect to every player for a random 5-20 seconds",
        "/loadtest cluster - Teleport every player near you",
        "/loadtest regroup - Rebuild everyone into groups of up to 8",
        "/loadtest clear - Remove active load-test effects from every player")]
    public sealed class LoadTestCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;

            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            switch (args[1].ToLowerInvariant())
            {
                case "effect":
                    ApplyDamageEffectToAllPlayers(client);
                    return;
                case "heal":
                    ApplyHealEffectToAllPlayers(client);
                    return;
                case "cluster":
                    ClusterAllPlayersAroundCaller(client);
                    return;
                case "regroup":
                    RegroupAllPlayers(client);
                    return;
                case "clear":
                    ClearLoadTestEffects(client);
                    return;
                default:
                    DisplaySyntax(client);
                    return;
            }
        }

        private static void ApplyDamageEffectToAllPlayers(GameClient client)
        {
            int appliedCount = 0;

            foreach (GamePlayer player in GetLoadTestPlayers())
            {
                int durationMs = Util.Random(5, 20) * 1000;
                ECSGameEffectFactory.Create(
                    new(player, durationMs, 1),
                    static (in ECSGameEffectInitParams initParams) => new LoadTestECSEffect(initParams));
                appliedCount++;
            }

            client.Out.SendMessage(
                $"Applied damaging load test effect to {appliedCount} player(s).",
                eChatType.CT_System,
                eChatLoc.CL_SystemWindow);
        }

        private static void ApplyHealEffectToAllPlayers(GameClient client)
        {
            int appliedCount = 0;

            foreach (GamePlayer player in GetLoadTestPlayers())
            {
                int durationMs = Util.Random(5, 20) * 1000;
                ECSGameEffectFactory.Create(
                    new(player, durationMs, 1),
                    static (in ECSGameEffectInitParams initParams) => new LoadTestHealECSEffect(initParams));
                appliedCount++;
            }

            client.Out.SendMessage(
                $"Applied healing load test effect to {appliedCount} player(s).",
                eChatType.CT_System,
                eChatLoc.CL_SystemWindow);
        }

        private static void ClusterAllPlayersAroundCaller(GameClient client)
        {
            int movedCount = 0;
            GamePlayer caller = client.Player;

            foreach (GamePlayer player in GetLoadTestPlayers())
            {
                int x = caller.X + Util.Random(-50, 50);
                int y = caller.Y + Util.Random(-50, 50);

                if (player.MoveTo(caller.CurrentRegionID, x, y, caller.Z, caller.Heading))
                    movedCount++;
            }

            client.Out.SendMessage(
                $"Clustered {movedCount} player(s) around {caller.Name}.",
                eChatType.CT_System,
                eChatLoc.CL_SystemWindow);
        }

        private static void RegroupAllPlayers(GameClient client)
        {
            Group group = null;
            int groupedCount = 0;

            foreach (GamePlayer player in GetLoadTestPlayers())
            {
                player.Group?.RemoveMember(player);

                if (group == null || group.MemberCount >= 8)
                {
                    group = new(player);
                    group.AddMember(player);
                    GroupMgr.AddGroup(group);
                }
                else
                    group.AddMember(player);

                groupedCount++;
            }

            client.Out.SendMessage(
                $"Regrouped {groupedCount} player(s) into parties of up to 8.",
                eChatType.CT_System,
                eChatLoc.CL_SystemWindow);
        }

        private static void ClearLoadTestEffects(GameClient client)
        {
            int clearedCount = 0;

            foreach (GamePlayer player in GetLoadTestPlayers())
            {
                bool removedAny = false;

                ECSGameEffect damageEffect = EffectListService.GetEffectOnTarget(player, eEffect.LoadTest);
                if (damageEffect != null)
                {
                    damageEffect.End();
                    removedAny = true;
                }

                ECSGameEffect healEffect = EffectListService.GetEffectOnTarget(player, eEffect.LoadTestHeal);
                if (healEffect != null)
                {
                    healEffect.End();
                    removedAny = true;
                }

                if (removedAny)
                    clearedCount++;
            }

            client.Out.SendMessage(
                $"Cleared load test effects from {clearedCount} player(s).",
                eChatType.CT_System,
                eChatLoc.CL_SystemWindow);
        }

        private static List<GamePlayer> GetLoadTestPlayers()
        {
            List<GamePlayer> players = ClientService.Instance.GetPlayers();
            players.RemoveAll(static player => player == null);
            return players;
        }
    }
}
