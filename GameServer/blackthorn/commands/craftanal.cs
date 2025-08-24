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

namespace DOL.GS.Commands
{
    [Cmd(
        "&craftanal",
        ePrivLevel.Admin,
        "craftanal.",
        "craftanal"
        )]
    public class CraftAnalHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        static List<DbCraftedXItem> allMaterials = null;
        static List<DbItemTemplate> allItems = null;
        public void OnCommand(GameClient client, string[] args)
        {
            BTPlayer player = client.Player as BTPlayer;
            if (player.CraftingPrimarySkill == eCraftingSkill.BasicCrafting)
            {
                player.Out.SendMessage($"Select a craft first", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }

            player.ChangeCraftingSkill(player.CraftingPrimarySkill, 1);
            player.ChangeCraftingSkill(eCraftingSkill.MetalWorking, 1);
            player.ChangeCraftingSkill(eCraftingSkill.ClothWorking, 1);
            player.ChangeCraftingSkill(eCraftingSkill.GemCutting, 1);
            player.ChangeCraftingSkill(eCraftingSkill.HerbalCrafting, 1);
            player.ChangeCraftingSkill(eCraftingSkill.LeatherCrafting, 1);

            player.Level = 5;
            player.Experience = GamePlayer.GetExperienceAmountForLevel(5);


            var craftedItems = GameServer.Database.SelectObjects<DbCraftedItem>(DB.Column("CraftingSkillType").IsEqualTo(player.CraftingPrimarySkill)).OrderBy(a => a.CraftingLevel).ToList();
            if (allMaterials == null)
            {
                allMaterials = GameServer.Database.SelectAllObjects<DbCraftedXItem>().ToList();
            }
            if (allItems == null || true)
            {
                var allMaterialsIds = allMaterials.Select(A => A.IngredientId_nb.ToLower()).Distinct().ToList();
                var allCraftedItemsIds = craftedItems.Select(A => A.Id_nb.ToLower()).Distinct().ToList();
                allItems = GameServer.Database.SelectAllObjects<DbItemTemplate>().Where(a => allMaterialsIds.Contains(a.Id_nb.ToLower()) || allCraftedItemsIds.Contains(a.Id_nb.ToLower())).ToList();
            }
            Console.WriteLine($"{craftedItems.Count} craftedItems");
            List<int> pointOutputs = new List<int>();
            long totalTimeToCraft = 0;
            long totalSpent = 0;
            long totalExp = 0;
            long expToGive = 0;
            int loops = 0; 
            AbstractCraftingSkill acraftSkill = CraftingMgr.getSkillbyEnum(player.CraftingPrimarySkill);
            List<string> ignoreList = new List<string>();
            int craftSkill = 1;
            int craftFails = 0;
            int craftSuccess = 0;
            while (craftSkill < 1100)
            {
                loops += 1;
                if (loops > 25000) break;
                if (player.Level > 45) break;

                //DbCraftedItem itemToCraft = craftedItems.Where(a => a.CraftingLevel > craftSkill - 10).FirstOrDefault(); ;

                int minCraftSkill = (player.Level * 20) - 10;   
                if (minCraftSkill > craftSkill + 30)
                {
                    minCraftSkill = craftSkill - 10;
                }
                //above is for optimising xp leveling

                minCraftSkill = craftSkill - 10;
                DbCraftedItem itemToCraft = craftedItems.Where(a => a.CraftingLevel >= minCraftSkill).FirstOrDefault(); ;
                if (itemToCraft == null)
                {
                    itemToCraft = craftedItems.Where(a => a.CraftingLevel > craftSkill - 50).FirstOrDefault(); ;
                }
                if (itemToCraft == null)
                {
                    player.Out.SendMessage($"cant find item at {craftSkill} :(", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    break;
                }
                if (loops % 400 == 0)
                {
                    //player.Out.SendMessage($"loop {loops} craftSkill {craftSkill} crafting {itemToCraft.CraftingLevel}  minCraftSkill:{minCraftSkill} player:{player.Level}  success:{craftSuccess} fails:{craftFails}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                }
                var recipe = RecipeDB.FindBy(ushort.Parse(itemToCraft.CraftedItemID));
                if (recipe == null)
                {
                    Console.WriteLine($"Recipe not found {itemToCraft.CraftedItemID}");
                    craftedItems.Remove(itemToCraft);
                    continue;

                }
                var materials = allMaterials.Where(a => a.CraftedItemId_nb.ToLower() == itemToCraft.Id_nb.ToLower()).ToList();
                var materialIds = materials.Select(b => b.IngredientId_nb.ToLower()).ToList();
                var materialItems = allItems.Where(a => materialIds.Contains(a.Id_nb.ToLower())).ToList();
                long materialsTotalPrice = 0;
                foreach (var material in materials)
                {
                    var materialItem = materialItems.Where(a => a.Id_nb.ToLower() == material.IngredientId_nb.ToLower()).FirstOrDefault();
                    materialsTotalPrice += (materialItem.Price * material.Count);
                }
                totalSpent += materialsTotalPrice;
                if (loops % 100 == 0)
                {
                   // player.Out.SendMessage($"Crafting item with level {itemToCraft.CraftingLevel}, we have {craftSkill} atm - {materialItems.Count} items with a total price of {materialsTotalPrice}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                }

                //player.CraftItem(ushort.Parse(itemToCraft.CraftedItemID));


                long timeToCraft = acraftSkill.GetCraftingTime(player, recipe);
                totalTimeToCraft += timeToCraft;
                if (Util.Chance(acraftSkill.CalculateChanceToMakeItem(player, recipe.Level)))
                {
                    craftSuccess += 1;
                    if (loops % 10 == 0)
                    {
                        //player.Out.SendMessage($" made item", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    }
                    var builtItem = allItems.Where(a => a.Id_nb.ToLower() == itemToCraft.Id_nb.ToLower()).FirstOrDefault();
                    int itemCount = 1;// Math.Max(1, builtItem.co);
                    int packSize = Math.Max(1, builtItem.PackSize);

                    long itemSellValue = builtItem.Price * itemCount / packSize * ServerProperties.Properties.ITEM_SELL_RATIO / 100;

                    if (!ignoreList.Contains(builtItem.Name) && craftSkill > 600)// && itemSellValue > materialsTotalPrice * 1.1)
                    {
                       // player.Out.SendMessage($"{builtItem.Name} sells for {Money.GetString(itemSellValue)} but materials cost {Money.GetString(materialsTotalPrice)}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                        ignoreList.Add(builtItem.Name);
                    }
                    totalSpent -= itemSellValue;

                    //acraftSkill.BuildCraftedItem(player, recipe);
                    acraftSkill.GainCraftingSkillPoints(player, recipe);
                    craftSkill = player.GetCraftingSkillValue(player.CraftingPrimarySkill);

                    if (loops % 250 == 0)
                    {

                       // playerLevel = GamePlayer.GetLevelForExp(totalExp);
                        if (expToGive > 0)
                        {
                            player.GainExperience(new(null, expToGive, 0, 0, 0, 0, 0, false, false, eXPSource.Crafting));
                            for (int i = 1; i <= 3; i++)
                            {
                                //player.GainExperience(eXPSource.Other, 0, 0, 0, 0, 0, false);//levelup
                            }
                            expToGive = 0;
                        } 
                    }
                    if (craftSkill % 100 == 0 && !pointOutputs.Contains(craftSkill))
                    {
                        pointOutputs.Add(craftSkill);
                        //playerLevel = 1;// GamePlayer.GetLevelForExp(totalExp); 
                        player.Out.SendMessage($"At {craftSkill} we have spent a total of {Money.GetString(totalSpent)} in {Math.Round((double)((double)totalTimeToCraft / 3600d), 2)} hours. Level {player.Level}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    } 
                    long xp = CraftingMgr.GetXPGainForRecipe(player, recipe, acraftSkill); 
                    if (loops % 100 == 0)
                    {
                        Console.WriteLine($"Added xp {xp}, now {expToGive}. recipe: {recipe.Level}, playerlevel: {player.Level}");
                    }
   
                    if (xp > 0)
                    {
                        totalExp += xp;
                        expToGive += xp;
                        // player.GainExperience(eXPSource.Crafting, xp);
                    }
                         
                }
                else
                {
                    craftFails += 1;
                    //player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractCraftingSkill.MakeItem.LoseNoMaterials", recipe.Product.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    //player.Out.SendPlaySound(eSoundType.Craft, 0x02);
                }

            }
           /* player.GainExperience(eXPSource.Crafting, totalExp);
            for (int i = 1; i <= 30; i++)
            {

                player.GainExperience(eXPSource.Other, 0);//levelup
            }*/
            player.Out.SendMessage($"Done now at {craftSkill}! Spent a total of {Money.GetString(totalSpent)} in {totalTimeToCraft} sec. Level {player.Level}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);





        }
    }
}