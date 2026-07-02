using System;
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
    [APIRoute(APIMethod.POST, "/mail/claim", "Claim mail item")]
    public class ClaimMail : InGameRouteHandler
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

            ClaimMailDto dto = JsonConvert.DeserializeObject<ClaimMailDto>(body);

            log.Info($"API claim mail {dto.objectId}");
            if (string.IsNullOrEmpty(dto.objectId))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no objectid"
                });
                return;
            }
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

            DBMail mail = DOL.GS.GameServer.Database.FindObjectByKey<DBMail>(dto.objectId);
            if (mail == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"mail not found",
                });
                return;
            }
            if (mail.IsClaimed)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"Already opened",
                });
                return;
            }
            if (mail.OwnerID != player.ObjectId)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"Not your mail"
                });
                return;
            }
            if (!string.IsNullOrEmpty(mail.ItemID)) {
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
            player.AddMoney(EMoneySource.Mail, mail.Money);
            mail.IsClaimed = true;
            mail.Dirty = true;
            mail.AllowAdd = true;
            GameServer.Database.SaveObject(mail);
            AuditLogService.Record(player, AuditLogService.MarketMailClaimed, new
            {
                player = AuditLogService.SnapshotPlayer(player),
                mailId = mail.ObjectId,
                mail.Title,
                mail.Text,
                mail.SenderID,
                mail.Money,
                mail.ItemID
            });

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
            });
        }
    }
    public class ClaimMailDto
    {
        public string objectId
        {
            get;
            set;
        }
    }
}
