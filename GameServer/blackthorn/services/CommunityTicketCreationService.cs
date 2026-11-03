using System;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS;

namespace DOL.GS.Services
{
    internal static class CommunityTicketCreationService
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(
            typeof(CommunityTicketCreationService));

        internal static async Task<bool> CreateAsync(
            DBTicket ticket,
            bool createForumTopic,
            BTPlayer playerForSearch)
        {
            if (ticket == null)
                return false;

            bool inserted = GameServer.Database.AddObject(ticket);
            if (!inserted || !ticket.IsPersisted)
            {
                log.Error($"Community ticket '{ticket.Title}' could not be persisted. AddObject={inserted}, IsPersisted={ticket.IsPersisted}");
                return false;
            }

            await TicketNotificationService.NotifyCreated(ticket);

            if (createForumTopic)
            {
                try
                {
                    string forumPostUrl = await ForumBugReportService.CreateTopicAsync(ticket);
                    if (!string.IsNullOrWhiteSpace(forumPostUrl))
                    {
                        ticket.ForumPostUrl = forumPostUrl;
                        ticket.Dirty = true;
                        bool linked = GameServer.Database.SaveObject(ticket);
                        if (!linked)
                        {
                            log.Error($"Ticket '{ticket.ID}' was saved, but its forum post URL could not be persisted");
                        }
                    }
                }
                catch (Exception ex)
                {
                    log.Error($"Ticket '{ticket.ID}' was saved but its phpBB topic could not be created: {ex.Message}", ex);
                }
            }

            if (ticket.Type == CommunityTicketTypes.Bug)
            {
                try
                {
                    await ReportBug.EnsureBugReportsCollectionExists();
                    var document = TypesenseService.ConvertTicketToTypesenseDocument(ticket, playerForSearch);
                    await TypesenseService.CreateDocument("bugreports", document);
                    log.Info($"Bug report '{ticket.Title}' inserted into Typesense");
                }
                catch (Exception ex)
                {
                    log.Error($"Ticket '{ticket.ID}' was saved but could not be indexed in Typesense: {ex.Message}", ex);
                }
            }

            return true;
        }
    }
}
