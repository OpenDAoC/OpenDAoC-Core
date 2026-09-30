using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&rpshare",
        ePrivLevel.Player,
        "Share part of the realm points you earn from enemy player kills with another of your characters.",
        "/rpshare - who you are sharing with, and how the split works",
        "/rpshare <name> - share with that character of yours",
        "/rpshare clear - stop sharing")]
    public class RpShareCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;

            if (IsSpammingCommand(client.Player, "rpshare"))
                return;

            GamePlayer player = client.Player;

            if (!RealmPointSharingPolicy.IsHeldBy(player))
            {
                Send(client, "You have nobody to share your victories with. It needs the Realm Point Sharing realm standing bonus, granted at realm standing rank 7.");
                return;
            }

            if (args.Length < 2)
            {
                SendStatus(client, player);
                return;
            }

            if (args[1].Equals("clear", System.StringComparison.OrdinalIgnoreCase))
            {
                Clear(client, player);
                return;
            }

            if (RealmPointSharingPolicy.TrySetTarget(player, args[1], out string message))
                Send(client, message);
            else
                Send(client, message ?? "Your realm point sharing could not be saved. Please try again.");
        }

        private static void Clear(GameClient client, GamePlayer player)
        {
            RealmPointSharingPolicy.ShareTarget target = RealmPointSharingPolicy.GetTarget(player);

            if (!target.IsSet)
            {
                Send(client, "You are not sharing your realm points with anyone.");
                return;
            }

            if (!RealmPointSharingPolicy.TryClearTarget(player))
            {
                Send(client, "Your realm point sharing could not be saved. Please try again.");
                return;
            }

            Send(client, $"You are no longer sharing your realm points with {target.Name}. Anything already set aside is still waiting for them.");
        }

        private static void SendStatus(GameClient client, GamePlayer player)
        {
            RealmPointSharingPolicy.ShareTarget target = RealmPointSharingPolicy.GetTarget(player);

            Send(client, target.IsSet
                ? $"You are sharing your realm points with {target.Name}."
                : "You are not sharing your realm points with anyone.");

            double relicFactor = RelicMgr.GetStandingFactor(player.Realm);
            double cost = RealmPointSharingPolicy.GetCostShare(relicFactor) * 100.0;
            double shared = RealmPointSharingPolicy.TargetShare * 100.0;
            double kept = RealmPointSharingPolicy.GetKeptShare(relicFactor) * 100.0;

            Send(client, $"When you RPs from killing another player, you keep {kept:0.#}%, {shared:0.#}% is set aside for the character you name, and {cost:0.#}% is the price of sharing and is lost. RPs from other sources aren't applied.");
            Send(client, "Your realm's relics change the price of sharing: each enemy relic your realm holds lowers it, and each of your realm's relics an enemy holds raises it.");
            Send(client, "Whatever is set aside is collected the next time you play that character.");
            Send(client, "/rpshare <name> - share with that character of yours, of this realm");
            Send(client, "/rpshare clear - stop sharing");
        }

        private static void Send(GameClient client, string message)
        {
            client.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
