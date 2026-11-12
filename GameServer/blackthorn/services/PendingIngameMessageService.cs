using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Services
{
    public static class PendingIngameMessageService
    {
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
        );

        public const string CategoryBugComment = "bug_comment";
        private const string CategoryOfflinePrivateMessage = "offline_private_message";
        private const string OfflinePrivateMessageHeader = "While you were offline, you received the following messages:";

        public static void DeliverPendingForPlayer(GamePlayer player)
        {
            if (player == null || string.IsNullOrWhiteSpace(player.ObjectId) || string.IsNullOrWhiteSpace(player.AccountName))
            {
                return;
            }

            List<DBPendingIngameMessage> pendingMessages = GameServer.Database.SelectObjects<DBPendingIngameMessage>(
                DB.Column("OwnerID").IsEqualTo(player.ObjectId)
                    .Or(DB.Column("OwnerID").IsEqualTo(player.AccountName))
            );

            if (pendingMessages == null || pendingMessages.Count == 0)
            {
                return;
            }

            if (pendingMessages.Count > 1)
            {
                pendingMessages.Sort(static (left, right) => left.CreatedAt.CompareTo(right.CreatedAt));
            }

            bool sentOfflinePrivateMessageHeader = false;
            for (int i = 0; i < pendingMessages.Count; i++)
            {
                DBPendingIngameMessage notification = pendingMessages[i];
                if (notification != null)
                {
                    DeliverNotification(player, notification, ref sentOfflinePrivateMessageHeader);
                    GameServer.Database.DeleteObject(notification);
                }
            }
        }

        public static bool QueueOfflinePrivateMessage(string ownerId, string senderName, string message)
        {
            if (string.IsNullOrWhiteSpace(ownerId) || string.IsNullOrWhiteSpace(senderName) || string.IsNullOrWhiteSpace(message))
                return false;

            try
            {
                DBPendingIngameMessage notification = new()
                {
                    OwnerID = ownerId,
                    Category = CategoryOfflinePrivateMessage,
                    Message = string.Concat(senderName, "\n", message),
                    CreatedAt = DateTime.UtcNow,
                };

                GameServer.Database.AddObject(notification);
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Failed to queue offline private message", ex);
                return false;
            }
        }

        public static void QueueSystemMessage(string ownerId, string category, string message)
        {
            if (string.IsNullOrWhiteSpace(ownerId) || string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            try
            {
                DBPendingIngameMessage notification = new()
                {
                    OwnerID = ownerId,
                    Category = string.IsNullOrWhiteSpace(category) ? null : category,
                    Message = message,
                    CreatedAt = DateTime.UtcNow,
                };

                GameServer.Database.AddObject(notification);
            }
            catch (Exception ex)
            {
                Log.Error("Failed to queue pending in-game message", ex);
            }
        }

        private static void DeliverNotification(
            GamePlayer player,
            DBPendingIngameMessage notification,
            ref bool sentOfflinePrivateMessageHeader
        )
        {
            if (string.Equals(notification.Category, CategoryOfflinePrivateMessage, StringComparison.OrdinalIgnoreCase))
            {
                if (!sentOfflinePrivateMessageHeader)
                {
                    player.Out.SendMessage(
                        OfflinePrivateMessageHeader,
                        eChatType.CT_System,
                        eChatLoc.CL_SystemWindow
                    );
                    sentOfflinePrivateMessageHeader = true;
                }

                int separatorIndex = notification.Message?.IndexOf('\n') ?? -1;
                if (separatorIndex > 0 && separatorIndex < notification.Message.Length - 1)
                {
                    string senderName = notification.Message[..separatorIndex];
                    string message = notification.Message[(separatorIndex + 1)..];
                    ChatUtil.SendSendMessage(player, "Social.ReceiveMessage.Private.Sends", senderName, message);
                    return;
                }
            }

            player.Out.SendMessage(
                notification.Message,
                eChatType.CT_System,
                eChatLoc.CL_SystemWindow
            );
        }
    }
}
