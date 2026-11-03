using System;
using System.Reflection;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.PacketHandler.Client.v168;
using DOL.GS.PlayerTitles;
using DOL.Logging;

namespace DOL.GS
{
    public class HardCoreLogin
    {
        private static readonly Logger Log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        [GameServerStartedEvent]
        public static void OnServerStart(DOLEvent e, object sender, EventArgs arguments)
        {
            GameEventMgr.AddHandler(GamePlayerEvent.GameEntered, new DOLEventHandler(HCPlayerEntered));
        }

        [GameServerStoppedEvent]
        public static void OnServerStop(DOLEvent e, object sender, EventArgs arguments)
        {
            GameEventMgr.RemoveHandler(GamePlayerEvent.GameEntered, new DOLEventHandler(HCPlayerEntered));
        }

        public static void HandleDeath(GamePlayer player, bool notify = true)
        {
            if (player?.DBCharacter == null)
                return;

            if (player.DeathCount == 0)
                player.DeathCount = 1;

            GameServer.Database.SaveObject(player.DBCharacter);

            if (notify)
                player.Out.SendMessage("Your character has fallen in a permanent-death mode. This character is now sealed in stone and cannot be played again.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static void HCPlayerEntered(DOLEvent e, object sender, EventArgs arguments)
        {
            if (sender is not GamePlayer player)
                return;

            // If player has died while a permanent-death mode was active, keep the character
            // visible in character select but prevent bypassing the lock by reconnecting.
            if (player.HasPermanentDeathMode && player.DeathCount > 0)
            {
                if (Log.IsWarnEnabled)
                    Log.Warn($"[CHARACTER MODE] player {player.Name} has {player.DeathCount} deaths and is locked by permanent death.");

                HandleDeath(player);
                player.Client.Out.SendPlayerQuit(false);
            }
        }
    }
}

namespace DOL.GS.Commands
{
    [Cmd(
        "&hardcore",
        ePrivLevel.Player,
        "Flags a player as Hardcore. Dying after activating Hardcore will result in the character deletion.",
        "/hardcore on")]
    public class HardcoreCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "hardcore"))
                return;

            if (client.Player.RealmPoints > 0)
                return;

            if (client.Player.HCFlag)
            {
                client.Out.SendMessage("Your Hardcore mode is ON! Death will result in the character deletion.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            if (!args[1].ToLower().Equals("on"))
                return;

            if (client.Player.Level != 1)
            {
                client.Out.SendMessage("You must be level 1 to activate Hardcore.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

            client.Out.SendCustomDialog("Do you really want to activate Hardcore mode? Death will be permanent until you complete level 50.", new CustomDialogResponse(HardcoreResponseHandler));
        }

        protected virtual void HardcoreResponseHandler(GamePlayer player, byte response)
        {
            if (response == 1)
            {
                if (player.Level > 1)
                {
                    player.Out.SendMessage("You must be level 1 to activate Hardcore.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    return;
                }

                player.Emote(eEmote.StagFrenzy);
                player.HCFlag = true;
                player.Out.SendMessage("Your HARDCORE mode is ON. Your character will be deleted at death.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
            else
                player.Out.SendMessage("Use the command again if you change your mind.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }
    }
}

namespace DOL.GS.PlayerTitles
{
    public class HardCoreTitle : SimplePlayerTitle
    {
        public override string GetDescription(GamePlayer player)
        {
            return "Hardcore";
        }

        public override string GetValue(GamePlayer source, GamePlayer player)
        {
            return "Hardcore";
        }

        public override void OnTitleGained(GamePlayer player)
        {
            player.Out.SendMessage("You have gained the Hardcore title!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        public override bool IsSuitable(GamePlayer player)
        {
            return player.HCCompleted || player.HCFlag;
        }
    }
}
