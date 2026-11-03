using DOL.GS.PacketHandler;
using DOL.GS.Commands.Structured;

namespace DOL.GS.Commands
{
    [CmdAttribute("&target", ePrivLevel.Player, "target a player by name", "/target <playerName>")]
    public class TargetCommandHandler : StructuredCommandHandler
    {
        private static readonly CommandSpec TargetCommand = CommandBuilder.Command(
            "&target",
            ePrivLevel.Player,
            "target a player by name",
            root => root
                .Syntax("/target <playerName>")
                .Arg("playerName")
                .Handler(ctx => TargetPlayer(ctx.Client, ctx.RawArgs)));

        protected override CommandSpec Command => TargetCommand;

        private static void TargetPlayer(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "target"))
                return;

            // [BT] ?
            GameLiving target = null;
            switch (args[1])
            {
                case "self":
                case "me":
                    target = client.Player;
                    break;
                case "leader":
                    target = client.Player.Group?.Leader;
                    break;
                case "pet":
                    target = client.Player.ControlledBrain?.Body;
                    break;
                default:
                    target = ClientService.Instance.GetPlayerByPartialName(args[1], out ClientService.PlayerGuessResult result);
                    break;

            }

            if (target != null)
            {
                if (!client.Player.IsWithinRadius(target, WorldMgr.YELL_DISTANCE) || target.IsStealthed || GameServer.ServerRules.IsAllowedToAttack(client.Player, target, true))
                {
                    client.Out.SendMessage($"You don't see {args[1]} around here!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                client.Out.SendChangeTarget(target);
                client.Player.TargetObject = target;
                client.Out.SendMessage($"You target {target.GetName(0, true)}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            client.Out.SendMessage($"You don't see {args[1]} around here!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
