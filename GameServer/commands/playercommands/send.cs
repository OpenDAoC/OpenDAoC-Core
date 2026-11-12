using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Services;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&send",
        new [] { "&tell", "&t" },
        ePrivLevel.Player,
        // Displays next to the command when '/cmd' is entered
        "Sends a private message to the target player.",
        "PLCommands.SendMessage.Syntax.Send")]
    public class SendCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length < 3)
            {
                // Message: '/send <targetName> <message>' - Sends a private message to the target player.
                ChatUtil.SendSystemMessage(client, "PLCommands.SendMessage.Syntax.Send", null);
                return;
            }

            if (IsSpammingCommand(client.Player, "send", 500))
            {
                // Message: "Slow down, you're typing too fast--make the moment last."
                ChatUtil.SendSystemMessage(client, "Social.SendMessage.Err.SlowDown", null);
                return;
            }

            string targetName = args[1];
            string nameToDisplay = string.IsNullOrEmpty(targetName) ? string.Empty : char.ToUpper(targetName[0]) + targetName[1..];
            string message = string.Join(" ", args, 2, args.Length - 2);
            ClientService.PlayerGuessResult result;
            GamePlayer targetPlayer = ClientService.Instance.GetPlayerByPartialName(targetName, out result);

            if (targetPlayer != null && !GameServer.ServerRules.IsAllowedToUnderstand(client.Player, targetPlayer))
                targetPlayer = null;

            if (targetPlayer == null)
            {
                DbCoreCharacter offlineCharacter = FindOfflineRecipient(nameToDisplay, client.Player);
                if (offlineCharacter == null)
                {
                    // Message: "{0} is not in the game, or is a member of another realm."
                    ChatUtil.SendSystemMessage(client, "Social.SendMessage.Err.OfflineOtherRealm", nameToDisplay);
                    return;
                }

                client.Out.SendCustomDialog(
                    $"The player {offlineCharacter.Name} is currently offline, do you still want to send the message to them?",
                    (_, response) => HandleOfflineSendConfirmation(
                        client,
                        offlineCharacter.ObjectId,
                        offlineCharacter.AccountName,
                        offlineCharacter.Name,
                        message,
                        response
                    )
                );
                return;
            }

            // prevent to send an anon GM a message to find him - but send the message to the GM - thx to Sumy
            if (targetPlayer.IsAnonymous && targetPlayer.Client.Account.PrivLevel > (uint) ePrivLevel.Player && targetPlayer != client.Player)
            {
                if (client.Account.PrivLevel == (uint) ePrivLevel.Player)
                {
                    // Message: "{0} is not in the game, or is a member of another realm."
                    ChatUtil.SendSystemMessage(client, "Social.SendMessage.Err.OfflineOtherRealm", nameToDisplay);
                    // Message: {0} tried to send you a message: "{1}"
                    ChatUtil.SendSendMessage(targetPlayer, "Social.ReceiveMessage.Staff.TriedToSend", client.Player.Name, message);
                }

                if (client.Account.PrivLevel > (uint) ePrivLevel.Player)
                {
                    // Let staff ignore anon state for other staff members
                    // Message: You send, "{0}" to {1} [ANON].
                    ChatUtil.SendSendMessage(client, "Social.SendMessage.Staff.YouSendAnon", message, targetPlayer.Name);
                    // Message: {0} [TEAM] sends, "{1}"
                    ChatUtil.SendGMMessage(targetPlayer, "Social.ReceiveMessage.Staff.SendsToYou", client.Player.Name, message);
                }

                return;
            }

            switch (result)
            {
                case ClientService.PlayerGuessResult.FOUND_MULTIPLE:
                {
                    // Message: "{0} is not a unique character name."
                    ChatUtil.SendSystemMessage(client, "Social.SendMessage.Err.NameNotUnique", nameToDisplay);
                    return;
                }
                case ClientService.PlayerGuessResult.FOUND_EXACT:
                case ClientService.PlayerGuessResult.FOUND_PARTIAL:
                {
                    if (targetPlayer.Client == client)
                    {
                        // Message: "You can't message yourself!"
                        ChatUtil.SendSystemMessage(client, "Social.SendMessage.Err.CantMsgYourself", null);
                    }
                    else
                    {
                        // Send the message
                        client.Player.SendPrivateMessage(targetPlayer, message);
                    }

                    return;
                }
            }
        }

        private static DbCoreCharacter FindOfflineRecipient(string targetName, GamePlayer sender)
        {
            if (sender == null || string.IsNullOrWhiteSpace(targetName))
            {
                return null;
            }

            DbCoreCharacter character = GameServer.Database.SelectObject<DbCoreCharacter>(
                DB.Column("Name").IsEqualTo(targetName)
            );

            if (character == null)
            {
                return null;
            }

            if (character.Realm != (int)sender.Realm)
            {
                return null;
            }

            if (string.Equals(character.ObjectId, sender.ObjectId, System.StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return character;
        }

        private static void HandleOfflineSendConfirmation(
            GameClient senderClient,
            string recipientObjectId,
            string recipientAccountName,
            string recipientName,
            string message,
            byte response
        )
        {
            if (senderClient?.Player == null ||
                string.IsNullOrWhiteSpace(recipientObjectId) ||
                string.IsNullOrWhiteSpace(recipientAccountName) ||
                string.IsNullOrWhiteSpace(recipientName))
            {
                return;
            }

            if (response != 0x01)
            {
                senderClient.Out.SendMessage(
                    "Offline message cancelled.",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow
                );
                return;
            }

            GamePlayer onlineRecipient = ClientService.Instance.GetPlayerByID(recipientObjectId);
            if (onlineRecipient != null)
            {
                if (!GameServer.ServerRules.IsAllowedToUnderstand(senderClient.Player, onlineRecipient))
                {
                    ChatUtil.SendSystemMessage(senderClient, "Social.SendMessage.Err.OfflineOtherRealm", recipientName);
                    return;
                }

                if (onlineRecipient.Client == senderClient)
                {
                    ChatUtil.SendSystemMessage(senderClient, "Social.SendMessage.Err.CantMsgYourself", null);
                    return;
                }

                senderClient.Player.SendPrivateMessage(onlineRecipient, message);
                return;
            }

            bool queued = PendingIngameMessageService.QueueOfflinePrivateMessage(
                recipientObjectId,
                senderClient.Player.Name,
                message
            );

            if (queued &&
                DiscordRuntimeSettings.NotificationsEnabled &&
                DiscordNotificationBotService.IsInitialized)
            {
                DBAccountSettings accountSettings = GameServer.Database.FindObjectByKey<DBAccountSettings>(
                    recipientAccountName);
                if (accountSettings != null && !string.IsNullOrWhiteSpace(accountSettings.DiscordID))
                {
                    DiscordNotificationBotService.TrySendOfflinePrivateMessageNotification(
                        accountSettings.DiscordID,
                        senderClient.Player.Realm,
                        senderClient.Player.Name,
                        message);
                }
            }

            senderClient.Out.SendMessage(
                $"Your message will be delivered to {recipientName} when they log in.",
                eChatType.CT_System,
                eChatLoc.CL_SystemWindow
            );
        }
    }
}
