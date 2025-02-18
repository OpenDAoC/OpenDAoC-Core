using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Mail;
using System.Reflection;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    public class ClaimAllMail
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public static async Task Handle(HttpContext c)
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
            GamePlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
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
            }
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
            });
        }
    }
}
