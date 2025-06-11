using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/market/buy", "Buy from market", runOnGameLoop: true)]
    public class BuyItem : InGameRouteHandler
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

            BuyItemDto dto = JsonConvert.DeserializeObject<BuyItemDto>(body);

            log.Info($"API buy item {dto.objectId} for {dto.price}");
            if (string.IsNullOrEmpty(dto.objectId) || dto.price <= 0)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no objectid"
                });
                return;
            }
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
           
            DbInventoryItem item = DOL.GS.GameServer.Database.SelectObject<DbInventoryItem>(DB.Column("Inventory_ID").IsEqualTo(dto.objectId));
            if (item == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"Item not found",
                });
                return;
            }
            if (!item.IsTradable)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"This is not sellable",
                });
                return;
            }
            if (!item.OwnerID.EndsWith("-forsale"))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"This is not for sale"
                });
                return;
            }
            if (dto.price != item.SellPrice)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"This item is listed for a different price"
                });
                return;
            }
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

            if (!player.RemoveMoney(item.SellPrice))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"You don't have enough money"
                });
                return;
            }


            string sellerId = item.OwnerID.Replace("-forsale", "");


            item.SlotPosition = (int)emptySlot;
            item.OwnerID = player.ObjectId;
            item.SellPrice = 0;
            player.Inventory.AddItem(emptySlot, item);

            MarketCache.RemoveItem(item);
            DOL.GS.GameServer.Database.SaveObject(item);
            player.Inventory.SaveIntoDatabase(player.InternalID);

            DBMail mail = new DBMail()
            {
                OwnerID = sellerId,
                Money = dto.price,
                IsClaimed = false,
                ItemID = null,
                SenderID = "auctionhouse",
                SentTime = DateTime.UtcNow,
                Title = "Item Sold",
                Text = $"Your {item.Name} has sold for {Money.GetShortString(dto.price)}!",
                AllowAdd = true,
                IconID = item.Model.ToString(),
                IconType = "item"
            };
            DOL.GS.GameServer.Database.AddObject(mail);
            
            // Send Discord notification to the seller if they have linked their Discord account
            try
            {
                // Get the account settings for the seller to check for Discord link
                var accountSettings = DOL.GS.GameServer.Database.FindObjectByKey<DBAccountSettings>(sellerId);
                if (accountSettings != null && !string.IsNullOrEmpty(accountSettings.DiscordID))
                {
                    // Format the message
                    string message = $"Your item **{item.Name}** has been sold to {player.Name} for {Money.GetShortString(dto.price)}!\n" +
                                     $"You can collect your earnings from your mail.";
                    
                    // Send the message via Discord asynchronously (fire and forget)
                    _ = DiscordGatewayService.SendDirectMessage(accountSettings.DiscordID, message);
                }
            }
            catch (Exception ex)
            {
            }

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
            });
        }
    }
    public class BuyItemDto
    {
        public string objectId
        {
            get;
            set;
        }
        public int price
        {
            get;
            set;
        }
    }
}
