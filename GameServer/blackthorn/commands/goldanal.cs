using System;
using System.Collections;
using System.Linq;
using System.Collections.Generic;
using DOL.Database;
using DOL.Events;
using DOL.GS.Effects;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Friends;
using BlackthornLauncher;
using DOL.GS.API;
using Newtonsoft.Json;
using WebSocketSharp.Server;
using DOL.Language;
using DOL.GS.Finance;
using Newtonsoft.Json.Linq;
using System.Threading.Tasks;
using static System.Net.Mime.MediaTypeNames;

namespace DOL.GS.Commands
{
    [Cmd(
        "&anagold",
        ePrivLevel.Admin,
        "anagold.",
        "anagold2"
        )]
    public class GoldAnalHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
         
        public void OnCommand(GameClient client, string[] args)
        {
            BTPlayer player = client.Player as BTPlayer;
            player.Advise($"Hello");
            Task t = new Task(() => DoStuff(client.Player as BTPlayer));
            t.Start();

        }

        async Task DoStuff(BTPlayer player)
        {
            player.TempProperties.SetProperty("IGNORE_IS_WITHIN_RADIUS", true);
            player.TempProperties.SetProperty("IGNORE_SENDMESSAGE", true);

            player.RemoveMoney(player.GetCurrentMoney());
            player.Level = 20;
            player.Experience = GamePlayer.GetExperienceAmountForLevel(player.Level);

            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack,
                         eInventorySlot.LastBackpack))
                player.Inventory.RemoveItem(item);


            Console.WriteLine($"Removed items");


            var regionNPCs = WorldMgr.GetNPCsFromRegion(player.CurrentRegionID).Where(a => a.Realm == eRealm.None).ToList();
            if (regionNPCs.Count < 1000)
            {
                player.Advise($"There's not enough npcs in this region");
                return;
            }
            foreach (GameNPC npc in regionNPCs.ToList())
            {
                string lootListId = npc.LootListID;
                if (string.IsNullOrEmpty(lootListId))
                {
                    lootListId = npc.Name.ToLower();
                }

                var lootList = LootGeneratorTemplateSets.GetLootTemplatesForName(lootListId);
                if (lootList == null)
                {
                    regionNPCs.Remove(npc);
                }
            }
            player.Advise($"imp starting");
            long itemMoney = 0;
            for (int i = 1; i <= 1000; i++)
            {
                GameNPC toKill = regionNPCs.FirstOrDefault(a => a.Level == player.Level + 2 && a.Realm == eRealm.None  && GameServer.ServerRules.IsAllowedToAttack(player, a, true) && (player.GetDistanceTo(a) < 6000));
                if (toKill == null)
                {
                    toKill = regionNPCs.FirstOrDefault(a => a.Level == player.Level + 2 && a.Realm == eRealm.None && GameServer.ServerRules.IsAllowedToAttack(player, a, true));
                }
                if (toKill == null)
                {
                    player.Advise($"imp Nothing to kill loop {i} {player.Level}");
                    continue;
                }

                if (i % 20 == 0)
                {
                    regionNPCs.Shuffle();
                }
              //  player.MoveTo(toKill.CurrentRegionID, toKill.X, toKill.Y, toKill.Z, 0);
              // await Task.Delay(10);
              //  toKill.TakeDamage(player, eDamageType.Heat, 99999999, 0);

                toKill.AddXPGainer(player, 100000);
                GameServer.ServerRules.OnNpcKilled(toKill, player);
                player.GainExperience(eXPSource.Enhancing, 1, false);

              //  player.Advise($"imp Killed {toKill.Name}");

                var filledSlots = player.Inventory.GetItemRange(eInventorySlot.FirstBackpack,
                         eInventorySlot.LastBackpack);
                if (filledSlots.Count > 20)
                {
                    player.Advise($"imp Clearing inventory, loop {i} - level {player.Level}");
                    itemMoney += SellInventory(player, filledSlots.ToList());
                }
            }
            var filledSlots2 = player.Inventory.GetItemRange(eInventorySlot.FirstBackpack,
                     eInventorySlot.LastBackpack);
            itemMoney += SellInventory(player, filledSlots2.ToList());

            player.TempProperties.SetProperty("IGNORE_SENDMESSAGE", false);
            player.Advise($"Item money: {Money.GetShortString(itemMoney)}");


            player.TempProperties.SetProperty("IGNORE_IS_WITHIN_RADIUS", false);

        }
        long SellInventory(BTPlayer player, List<DbInventoryItem> filledSlots)
        {
            long inventoryCost = 0;
            foreach (var item in filledSlots)
            {
                int itemCount = Math.Max(1, item.Count);
                int packSize = Math.Max(1, item.PackSize);

                long val = item.Price * itemCount / packSize * ServerProperties.Properties.ITEM_SELL_RATIO / 100;

                if (item.Price == 1 && val == 0)
                    val = item.Price * itemCount / packSize;

                if (!item.IsDropable)
                {
                    val = 0;
                }

                inventoryCost += val;
                player.Inventory.RemoveItem(item);
            }
            player.Advise($"imp sold {filledSlots.Count} for {Money.GetShortString(inventoryCost)}");
            return inventoryCost;
        }
    }
}