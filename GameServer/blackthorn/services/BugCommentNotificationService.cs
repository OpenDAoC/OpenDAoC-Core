using System;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Services
{
    public static class BugCommentNotificationService
    {
        private const int MaxPreviewLength = 90;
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

            GamePlayer owner = ClientService.Instance.GetClientFromAccountName(ticket.OwnerID)?.Player;
            if (owner != null)
            {
                owner.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            QueueOfflineNotification(ticket.OwnerID, message);
        }

        private static void QueueOfflineNotification(string ownerId, string message)
        {
            PendingIngameMessageService.QueueSystemMessage(ownerId, PendingIngameMessageService.CategoryBugComment, message);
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
