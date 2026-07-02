using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Mail;
using System.Reflection;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Services;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/mail/claim-all", "Claim all mail items")]
    public class ClaimAllMail : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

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


            log.Info($"API ClaimAllMail");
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

            if (!CharacterModeRules.CanUseSharedEconomy(player, true))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Race to 50 characters cannot claim mail"
                });
                return;
            }

            List<DBMail> allMail = DOL.GS.GameServer.Database.SelectObjects<DBMail>(DB.Column("OwnerID").IsEqualTo(player.ObjectId).And(DB.Column("IsClaimed").IsEqualTo(false))).ToList();

            foreach (DBMail mail in allMail)
            {
                if (!string.IsNullOrEmpty(mail.ItemID))
                {
                    var emptySlot = player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (emptySlot == eInventorySlot.Invalid)
                    {
                        await c.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            error = $"Inventory full"
                        });
                        return;
                    }

                }
                if (mail.Money > 0)
                {
                    player.Out.SendMessage($"You receive {Money.GetShortString(mail.Money)} from your mail!", PacketHandler.eChatType.CT_System, PacketHandler.eChatLoc.CL_ChatWindow);
                    player.AddMoney(EMoneySource.Mail, mail.Money);
                }
                mail.IsClaimed = true;
                mail.Dirty = true;
                mail.AllowAdd = true;

                GameServer.Database.SaveObject(mail);
                AuditLogService.Record(player, AuditLogService.MarketMailClaimed, new
                {
                    player = AuditLogService.SnapshotPlayer(player),
                    claimAll = true,
                    mailId = mail.ObjectId,
                    mail.Title,
                    mail.Text,
                    mail.SenderID,
                    mail.Money,
                    mail.ItemID
                });
            }
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
            });
        }
    }
}
