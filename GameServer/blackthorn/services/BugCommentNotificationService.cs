using System;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Services
{
    public static class BugCommentNotificationService
    {
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
        );

        private const int MaxPreviewLength = 90;
        private const string CategoryBugComment = "bug_comment";

        public static void NotifyTicketOwner(DBTicket ticket, DBTicketComment comment)
        {
            if (ticket == null || comment == null || string.IsNullOrWhiteSpace(ticket.OwnerID))
            {
                return;
            }

            // No notification if users comment on their own ticket.
            if (string.Equals(ticket.OwnerID, comment.OwnerID, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string senderName = string.IsNullOrWhiteSpace(comment.OwnerName)
                ? "Someone"
                : comment.OwnerName;
            string message = BuildBugCommentMessage(ticket.Title, senderName, comment.Text);

            var owner = ClientService.Instance.GetPlayerByID(ticket.OwnerID);
            if (owner != null)
            {
                owner.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            QueueOfflineNotification(ticket.OwnerID, message);
        }

        public static void DeliverPendingForPlayer(GamePlayer player)
        {
            if (player == null || string.IsNullOrWhiteSpace(player.ObjectId))
            {
                return;
            }

            var pending = GameServer.Database
                .SelectObjects<DBPendingIngameMessage>(
                    DB.Column("OwnerID").IsEqualTo(player.ObjectId)
                )
                .OrderBy(m => m.CreatedAt)
                .ToList();

            foreach (var notification in pending)
            {
                player.Out.SendMessage(
                    notification.Message,
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow
                );
                GameServer.Database.DeleteObject(notification);
            }
        }

        private static void QueueOfflineNotification(string ownerId, string message)
        {
            try
            {
                var notification = new DBPendingIngameMessage
                {
                    OwnerID = ownerId,
                    Category = CategoryBugComment,
                    Message = message,
                    CreatedAt = DateTime.UtcNow,
                };

                GameServer.Database.AddObject(notification);
            }
            catch (Exception ex)
            {
                Log.Error("Failed to queue pending bug notification", ex);
            }
        }

        private static string BuildBugCommentMessage(
            string ticketTitle,
            string senderName,
            string commentText
        )
        {
            string safeTitle = string.IsNullOrWhiteSpace(ticketTitle)
                ? "your bug report"
                : ticketTitle;
            string safeComment = string.IsNullOrWhiteSpace(commentText)
                ? ""
                : commentText.Trim();

            if (safeComment.Length > MaxPreviewLength)
            {
                safeComment = safeComment.Substring(0, MaxPreviewLength - 3) + "...";
            }

            return string.IsNullOrWhiteSpace(safeComment)
                ? $"[Bugs] {senderName} added a new comment on '{safeTitle}'."
                : $"[Bugs] {senderName} commented on '{safeTitle}': \"{safeComment}\"";
        }
    }
}
