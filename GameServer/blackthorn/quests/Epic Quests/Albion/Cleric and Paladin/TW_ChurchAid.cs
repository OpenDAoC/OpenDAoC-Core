using Discord;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.GS.PlayerClass;
using DOL.GS.Quests;
using DOL.GS.Trainer;
using log4net;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Timers;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_SpeakWithCPTrainer), Order = 1)]
    [QuestStep(typeof(Step_DeliverLetterToCaptain), Order = 2)]
    [QuestStep(typeof(Step_SpeakWithCemmethBudgwold), Order = 3)]
    [QuestStep(typeof(Step_CollectFirstRiverSpriteToe), Order = 4)]
    [QuestStep(typeof(Step_CollectSecondRiverSpriteToe), Order = 5)]
    [QuestStep(typeof(Step_CollectThirdRiverSpriteToe), Order = 6)]
    [QuestStep(typeof(Step_CompleteChurchAid), Order = 7)]
    public class Quest_TW_ChurchAid : BlackthornQuest
    {
        //Traveler's Way -- Church Aid
        public const int QUEST_ID = 700002;
        public const string uuid = "Quest_TW_ChurchAid";

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public Quest_TW_ChurchAid(DBRewardQuest dataQuest)
            : base(dataQuest)
        {

        }

        public Quest_TW_ChurchAid(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {

        }

        public override string Story
        {
            get
            {
                return "The Church calls upon you to aid in protecting the realm's faithful. The Trainer in Camelot has given you " +
                       "a letter of utmost importance that must be delivered to the Captain stationed in Humberton. This Captain will " +
                       "then direct you to Cemmeth Budgwold, a faithful guardian stationed by the drawbridge in Cotswold village. " +
                       "Cemmeth faces a dire threat, River Sprites have been plaguing the riverbanks, disrupting the peace and " +
                       "threatening the safety of travelers and pilgrims. You must collect three River Sprite toes as proof of " +
                       "your victory over these vile creatures, delivering each toe to Cemmeth as you claim them.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "Deliver the letter from the Trainer to Captain Ryder in Humberton, then seek out Cemmeth Budgwold " +
                       "by the drawbridge in Cotswold. Help cleanse the riverbanks of River Sprites and bring Cemmeth three of their toes.";
            }
        }

        // This method is called when the quest is being offered
        public override bool CanObjectStartQuest(GameObject obj)
        {
            // Camelot City
            if (obj.CurrentRegionID != 10)
                return false;

            if (obj is ClericTrainer)
                return true;

            if (obj is PaladinTrainer)
                return true;

            return false;
        }

        public override bool CheckQuestQualification(GameObject giver, GamePlayer player)
        {
            if (!base.CheckQuestQualification(giver, player)) return false;

            return giver is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            if (!this.GoalsCompleted()) return false;

            return npc.Name == "Cemmeth Budgwold" && npc is GameNPC;
        }

        public override void AbortQuest()
        {
            base.AbortQuest();
            
            // Remove quest items
            var letter = m_questPlayer.Inventory.GetFirstItemByID("quest_church_letter", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            var toe = m_questPlayer.Inventory.GetFirstItemByID("quest_river_sprite_toe", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            
            if (letter != null)
            {
                m_questPlayer.Inventory.RemoveItem(letter);
                m_questPlayer.Out.SendMessage("The Church letter has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
            
            if (toe != null)
            {
                m_questPlayer.Inventory.RemoveItem(toe);
                m_questPlayer.Out.SendMessage("The River Sprite toe has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
        }

        public static void InitializeQuest()
        {
            try
            {
                var existingQuest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(uuid));
                if (existingQuest != null)
                {
                    log.Info($"{uuid} already exists in database.");
                    if (GameObject.DataQuestCache.Any(q => q.DBDataQuest?.UUID == uuid) == false)
                        GameObject.AddDataQuestToCache(new Quest_TW_ChurchAid(existingQuest));
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = QUEST_ID,
                    Name = "Traveler's Way - Church Aid",
                    Category = "Epic",
                    StartObject = "{}",
                    Summary = "Deliver the Church's letter and help defend Humberton's waterways.",
                    StoryText = "The Church sends you to aid Humberton and Cotswold against River Sprite attacks.",
                    AcceptText = "Speak with your trainer in Camelot City to begin this mission.",
                    MaxCount = 1,
                    MinLevel = 20,
                    MaxLevel = 50,
                    RewardMoney = 0,
                    RewardXP = 0,
                    RewardRP = 0,
                    FinishType = 1,
                    Type = 0,
                    StartTime = DateTime.UtcNow,
                    Creator = "Quest_TW_ChurchAid",
                    UUID = uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(Quest_TW_ChurchAid).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = QUEST_ID,
                    Description = "Speak with your trainer in Camelot to receive your sacred mission.",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new Quest_TW_ChurchAid(dbQuest));

                log.Info($"{uuid} initialized in database.");
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize {uuid}: {ex.Message}", ex);
            }
        }
    }

    public static class Quest_TW_ChurchAidBootstrap
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            Quest_TW_ChurchAid.InitializeQuest();

            if (log.IsInfoEnabled)
                log.Info("Quest_TW_ChurchAidBootstrap initialized.");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
        }
    }

    public class Step_SpeakWithCPTrainer : BlackthornQuestStep
    {
        public Step_SpeakWithCPTrainer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with your Trainer in Camelot to receive your sacred mission.";
            }
        }
        
        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            trainer.SayTo(wArgs, $"Greetings, {wArgs.Name}. The Church has need of your services in a matter of great urgency. " +
                                 $"Evil sprites have been troubling the faithful along our sacred waterways, and we must [act swiftly].");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameTrainer trainer || trainer.TrainedClass != (eCharacterClass)wArgs.CharacterClass.ID)
                return;

            switch (args.Text)
            {
                case "act swiftly":
                    trainer.SayTo(wArgs, $"Indeed. I have prepared a letter that must reach Captain Ryder stationed in Humberton. " +
                                         $"He coordinates our efforts to protect the realm's waterways. Take this [letter] to him with all haste.");
                    break;
                    
                case "letter":
                    // Check inventory space first
                    if (!wArgs.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                    {
                        wArgs.Out.SendMessage("Your inventory is full! Clear space to receive the Church letter.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    DbItemTemplate letterTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_church_letter");
                    if(letterTemplate == null)
                    {
                        wArgs.Out.SendMessage("The Church letter could not be found.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        return;
                    }
                    if (letterTemplate != null)
                    {
                        GameInventoryItem letter = GameInventoryItem.Create(letterTemplate);

                        if (wArgs.ReceiveItem(trainer, letter))
                        {                           
                            trainer.SayTo(wArgs, $"Guard this letter well, {wArgs.Name}. Travel to Humberton and deliver it to Captain Ryder there. " +
                                                 $"He will guide you in the Church's sacred mission to cleanse the waterways.");
                            this.Quest.AdvanceQuestStep();
                        }
                        else
                        {
                            wArgs.Out.SendMessage("Your inventory is full! The Church letter has been dropped on the ground.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        }
                    }
                    break;
            }
        }

        public override void OnGiveItemToPlayer(ReceiveItemEventArgs args)
        {
            var player = args.Target as BTPlayer;
            if (player == null || args.Item.Id_nb != "quest_church_letter") return;

            player.Out.SendMessage($"You have received a sacred letter from the Church. It bears the seal of divine authority and feels warm to the touch.", 
                                  eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
        }
        
        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }

    public class Step_DeliverLetterToCaptain : BlackthornQuestStep
    {
        public Step_DeliverLetterToCaptain(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Travel to Humberton and deliver the Church letter to Captain Ryder.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Captain Ryder")
            {
                var letter = wArgs.Inventory.GetFirstItemByID("quest_church_letter", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                
                if (letter != null)
                {
                    npc.SayTo(wArgs, $"Ah, {wArgs.Name}, you bear correspondence from the Church. I have been expecting such a [missive].");
                }
                else
                {
                    npc.SayTo(wArgs, $"Greetings, {wArgs.Name}. I am expecting important correspondence from the Church. " +
                                     $"Have you perhaps lost the letter you were meant to deliver?");
                }
            }
            if (npc is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)wArgs.CharacterClass.ID)
            {
                trainer.SayTo(wArgs, $"Travel to Humberton and deliver the Church letter to Captain Ryder there. " +
                                     $"He will guide you in the Church's sacred mission to cleanse the waterways.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            var letter = wArgs.Inventory.GetFirstItemByID("quest_church_letter", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (npc.Name == "Captain Ryder")
            {
                switch (args.Text)
                {
                    case "missive":
                        
                        if (letter != null)
                        {                      
                            wArgs.Out.SendMessage("You hand the Church letter to the Captain.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                            
                            npc.SayTo(wArgs, $"~The Captain reads the letter carefully, his expression growing more serious~");
                            npc.SayTo(wArgs, $"This is grave news indeed. The River Sprites have become bolder in their attacks. " +
                                             $"You must seek out Cemmeth Budgwold in Cotswold village. He guards the drawbridge there and " +
                                             $"has been reporting these disturbances. Tell him the Church [sanctions] your mission.");
                        }
                        else
                        {
                            npc.SayTo(wArgs, $"First deliver the letter you carry, then I shall guide you further in this sacred mission.");
                        }
                        break;
                        
                    case "sanctions":                 
                        if (letter != null)
                        {
                            wArgs.Inventory.RemoveItem(letter);
                            npc.SayTo(wArgs, $"Cemmeth Budgwold stands vigilant by the drawbridge in Cotswold. He has one silver and some copper " +
                                             $"to reward those who aid the Church in this matter. May your mission cleanse the waterways of evil.");
                            this.Quest.AdvanceQuestStep();
                        }
                        else
                        {
                            npc.SayTo(wArgs, $"First deliver the letter you carry, then I shall guide you further in this sacred mission.");
                        }
                        break;
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Captain Ryder";
        }
    }

    public class Step_SpeakWithCemmethBudgwold : BlackthornQuestStep
    {
        public Step_SpeakWithCemmethBudgwold(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Find Cemmeth Budgwold by the drawbridge in Cotswold village.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Cemmeth Budgwold")
            {
                npc.SayTo(wArgs, $"Greetings, {wArgs.Name}. I am Cemmeth Budgwold, guardian of this crossing. " +
                                 $"The Captain in Humberton has sent word that you come with the Church's [blessing]?");
            }
            if (npc.Name == "Captain Ryder")
            {
                npc.SayTo(wArgs, $"Find Cemmeth Budgwold by the drawbridge in Cotswold village.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Cemmeth Budgwold")
            {
                switch (args.Text)
                {
                    case "blessing":
                        npc.SayTo(wArgs, $"Excellent! Then you are here to help with our dire situation. The riverbanks around here " +
                                         $"have been plagued by River Sprites, vile creatures that torment travelers and disrupt " +
                                         $"the peaceful flow of commerce. I need proof that these [threats] have been dealt with.");
                        break;
                        
                    case "threats":
                        npc.SayTo(wArgs, $"Aye, the River Sprites must be eliminated. They're not the smaller Spritelings, mind you, " +
                                         $"but the full-grown River Sprites that lurk along the waterways. Bring me 3 of their grotesque toes " +
                                         $"as proof of your victory. Take this for your upcoming [efforts].");
                        break;
                        
                    case "efforts":
                        // Give the initial reward
                        wArgs.AddMoney(EMoneySource.QuestReward, 100 + Util.Random(1, 50)); // 1 silver plus some random copper
                        wArgs.Out.SendMessage("Cemmeth Budgwold gives you one silver and some copper coins.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        
                        npc.SayTo(wArgs, $"This is but a token of the Church's appreciation. When you bring me the first River Sprite toe, " +
                                         $"I shall explain more about these creatures and guide you to eliminate them all. " +
                                         $"Remember, you must slay only River Sprites, not Spritelings. Each one you slay will yield a toe for collection.");
                        this.Quest.AdvanceQuestStep();
                        break;
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Cemmeth Budgwold";
        }
    }

    public class Step_CollectFirstRiverSpriteToe : BlackthornQuestStep
    {
        public Step_CollectFirstRiverSpriteToe(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return Current > 0
                    ? "Return to Cemmeth Budgwold with the first River Sprite toe."
                    : "Hunt River Sprites along the riverbanks and collect one toe.";

            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            if (args.Target.Name.ToLower().Contains("river sprite"))
            {
                var player = this.Player;
                if (player != null)
                {
                    // Always give a toe when killing River Sprites
                    var existingToe = player.Inventory.GetFirstItemByID("quest_river_sprite_toe", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (existingToe == null)
                    {
                        if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                        {
                            player.Out.SendMessage("Your inventory is full! Clear space to receive the River Sprite toe.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        DbItemTemplate toeTemplate = GameServer.Database.SelectObject<DbItemTemplate>(DB.Column("Id_nb").IsEqualTo("quest_river_sprite_toe"));
                        if (toeTemplate != null)
                        {
                            GameInventoryItem toe = GameInventoryItem.Create(toeTemplate);
                            if (player.ReceiveItem(args.Target, toe))
                            {
                                Current++;
                                player.Out.SendMessage("A River Sprite has been slain! Return to Cemmeth Budgwold with the toe.",
                                                      eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                                player.Out.SendMessage("You slice off a grotesque, webbed toe from the fallen River Sprite. Return it to Cemmeth Budgwold.",
                                eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                            }
                            else
                            {
                                player.Out.SendMessage("Your inventory is full! The River Sprite toe has been dropped on the ground.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                                WorldInventoryItem groundItem = player.CreateItemOnTheGround(toe);
                                if (groundItem != null)
                                {
                                    groundItem.AddOwner(player);
                                }
                            }
                            player.Out.SendQuestListUpdate();
                        }
                    }
                    else
                    {
                        player.Out.SendMessage("You already carry a River Sprite toe. Deliver it to Cemmeth before collecting another.", 
                                              eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                }
            }
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            var player = this.Player;
            if (player == null || args.Item.Id_nb != "quest_river_sprite_toe") return;

            player.Out.SendMessage($"The grotesque toe is still damp with river water and gives off a foul, marshy odor. This will serve as undeniable proof of your victory.", 
                                  eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Cemmeth Budgwold")
                return;

            var toe = wArgs.Inventory.GetFirstItemByID("quest_river_sprite_toe", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (toe != null)
            {
                wArgs.Inventory.RemoveItem(toe);
                wArgs.Out.SendMessage("You give the first River Sprite toe to Cemmeth Budgwold.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);

                npc.SayTo(wArgs, $"Excellent work, {wArgs.Name}! This is indeed from a true River Sprite. " +
                                 $"The creatures are more dangerous than they appear, their presence corrupts the very water itself. " +
                                 $"I need a [second] toe to ensure we're making progress against their numbers.");
                this.Quest.AdvanceQuestStep();
            }
            else
            {
                npc.SayTo(wArgs, $"Hunt the River Sprites along the riverbanks and bring me their toes as proof. " +
                                 $"Remember, each River Sprite will always drop a toe when slain.");
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Cemmeth Budgwold";
        }
    }

    public class Step_CollectSecondRiverSpriteToe : BlackthornQuestStep
    {
        public Step_CollectSecondRiverSpriteToe(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return Current > 0
                     ? "Return the second River Sprite toe to Cemmeth Budgwold."
                     : "Hunt another River Sprite and collect the second toe for Cemmeth Budgwold.";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            if (args.Target.Name.ToLower().Contains("river sprite"))
            {
                var player = this.Player;
                if (player != null)
                {
                    var existingToe = player.Inventory.GetFirstItemByID("quest_river_sprite_toe", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (existingToe == null)
                    {
                        if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                        {
                            player.Out.SendMessage("Your inventory is full! Clear space to receive the River Sprite toe.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (Current >= Target)
                        {
                            player.Out.SendMessage("You already collected one toe. Return it to Cemmeth Budgwold.",
                            eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        }
                        else
                        {                           
                            DbItemTemplate toeTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_river_sprite_toe");
                            if (toeTemplate != null)
                            {
                                GameInventoryItem toe = GameInventoryItem.Create(toeTemplate);
                                if (player.ReceiveItem(args.Target, toe))
                                {
                                    Current++;
                                    player.Out.SendMessage("A River Sprite has been slain! Return to Cemmeth Budgwold with the toe.",
                                                          eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                                    player.Out.SendMessage("You carefully harvest another grotesque toe from the River Sprite's corpse. Return it to Cemmeth Budgwold.",
                                                          eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                                }
                                else
                                {
                                    player.Out.SendMessage("Your inventory is full! The River Sprite toe has been dropped on the ground.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                                    WorldInventoryItem groundItem = player.CreateItemOnTheGround(toe);
                                    if (groundItem != null)
                                    {
                                        groundItem.AddOwner(player);
                                    }
                                }
                                player.Out.SendQuestListUpdate();
                            }
                        }
                    }
                }
            }
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            var player = this.Player;
            if (player == null || args.Item.Id_nb != "quest_river_sprite_toe") return;

            player.Out.SendMessage($"This second toe shows signs of corruption, its flesh is mottled and discolored, evidence of the sprite's unnatural taint.", 
                                  eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Cemmeth Budgwold")
                return;

            var toe = wArgs.Inventory.GetFirstItemByID("quest_river_sprite_toe", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (toe != null)
            {
                wArgs.Inventory.RemoveItem(toe);
                wArgs.Out.SendMessage("You give the second River Sprite toe to Cemmeth Budgwold.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);

                npc.SayTo(wArgs, $"Two down! Your efforts are greatly appreciated. The waterway is already feeling safer. " +
                                 $"But I need one more toe, the [third] and final one to ensure we've dealt a significant " +
                                 $"blow to their population.");
                this.Quest.AdvanceQuestStep();
            }
            else
            {
                npc.SayTo(wArgs, $"I still need the second River Sprite toe. Continue hunting them along the riverbanks.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Cemmeth Budgwold")
                return;

            switch (args.Text)
            {
                case "second":
                    npc.SayTo(wArgs, $"Aye, hunt down another River Sprite and bring me its toe. " +
                                     $"Each one eliminated makes our waterways safer for honest folk.");
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Cemmeth Budgwold";
        }
    }

    public class Step_CollectThirdRiverSpriteToe : BlackthornQuestStep
    {
        public Step_CollectThirdRiverSpriteToe(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return Current > 0
                    ? "Return the third and final River Sprite toe to Cemmeth Budgwold."
                    : "Hunt the final River Sprite and collect the third toe for Cemmeth Budgwold.";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            if (args.Target.Name.ToLower().Contains("river sprite"))
            {
                var player = this.Player;
                if (player != null)
                {
                    var existingToe = player.Inventory.GetFirstItemByID("quest_river_sprite_toe", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (existingToe == null)
                    {
                        if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                        {
                            player.Out.SendMessage("Your inventory is full! Clear space to receive the River Sprite toe.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                            return;
                        }
                        if (Current >= Target)
                        {
                            player.Out.SendMessage("You already collected one toe. Return it to Cemmeth Budgwold.",
                            eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        }
                        else
                        {                       
                            DbItemTemplate toeTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_river_sprite_toe");
                            if (toeTemplate != null)
                            {
                                GameInventoryItem toe = GameInventoryItem.Create(toeTemplate);
                                if (player.ReceiveItem(args.Target, toe))
                                {
                                    Current++;
                                    player.Out.SendMessage("A River Sprite has been slain! Return to Cemmeth Budgwold with the toe.",
                                                          eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                                    player.Out.SendMessage("You claim the final River Sprite toe, completing your grim collection. Return it to Cemmeth Budgwold.",
                                                          eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                                }
                                else
                                {
                                    player.Out.SendMessage("Your inventory is full! The River Sprite toe has been dropped on the ground.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                                    WorldInventoryItem groundItem = player.CreateItemOnTheGround(toe);
                                    if (groundItem != null)
                                    {
                                        groundItem.AddOwner(player);
                                    }
                                }
                            }
                            player.Out.SendQuestListUpdate();
                        }
                    }
                }
            }
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            var player = this.Player;
            if (player == null || args.Item.Id_nb != "quest_river_sprite_toe") return;

            player.Out.SendMessage($"This final toe completes your collection. Its webbed flesh bears the unmistakable mark of the sprites' malevolent nature.", 
                                  eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Cemmeth Budgwold")
                return;

            var toe = wArgs.Inventory.GetFirstItemByID("quest_river_sprite_toe", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (toe != null)
            {
                wArgs.Inventory.RemoveItem(toe);
                wArgs.Out.SendMessage("You give the third and final River Sprite toe to Cemmeth Budgwold.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);

                npc.SayTo(wArgs, $"Outstanding! You have completed your sacred mission admirably. Three River Sprite toes " +
                                 $"prove your dedication to the Church and the safety of our realm. The riverbanks are much [safer] now.");
                this.Quest.AdvanceQuestStep();
            }
            else
            {
                npc.SayTo(wArgs, $"I still need the third and final River Sprite toe to complete your mission.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Cemmeth Budgwold")
                return;

            switch (args.Text)
            {
                case "third":
                    npc.SayTo(wArgs, $"Yes, one final River Sprite toe will complete your mission. " +
                                     $"The Church will be most pleased with your dedication to protecting the faithful.");
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Cemmeth Budgwold";
        }
    }

    public class Step_CompleteChurchAid : BlackthornQuestStep
    {
        public Step_CompleteChurchAid(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Speak with Cemmeth Budgwold to complete your service to the Church.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Cemmeth Budgwold")
                return;

            npc.SayTo(wArgs, $"You have served the Church and the realm well, {wArgs.Name}. The River Sprites that once " +
                             $"plagued these waterways have been dealt a significant blow. Travelers and pilgrims can now " +
                             $"pass more safely, and the corrupted waters will begin to [cleanse] themselves.");
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc || npc.Name != "Cemmeth Budgwold")
                return;

            switch (args.Text)
            {
                case "safer":
                    npc.SayTo(wArgs, $"Indeed! Your actions have protected countless innocent souls who depend on these waterways. " +
                                     $"The Church will remember your faithful service, and I pray that your path continues " +
                                     $"to be blessed with righteousness and [purpose].");
                    break;

                case "cleanse":
                case "purpose":
                    npc.SayTo(wArgs, $"You have proven yourself a true defender of the faith, {wArgs.Name}. " +
                                     $"May your continued service to the Church bring peace to our troubled realm. " +
                                     $"Go now with the blessings of the faithful, your mission here is complete.");

                    wArgs.Out.SendMessage("The Church recognizes your faithful service to protect the realm's waterways.",
                                         eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    this.Quest.AdvanceQuestStep();
                    break;
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Cemmeth Budgwold";
        }
    }

    public static class Quest_TW_ChurchAid_Initializer
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static void InitializeQuest()
        {
            try
            {
                var existingQuest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(Quest_TW_ChurchAid.uuid));
                if (existingQuest != null)
                {
                    if (GameObject.DataQuestCache.Any(q => q.DBDataQuest.UUID == Quest_TW_ChurchAid.uuid) == false)
                        GameObject.AddDataQuestToCache(new Quest_TW_ChurchAid(existingQuest));
                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = Quest_TW_ChurchAid.QUEST_ID,
                    Name = "Church Aid",
                    Category = "Epic",
                    StartObject = "{}",
                    Summary = "Help the Church protect the faithful by cleansing the riverbanks of River Sprites.",
                    StoryText = "The Church calls upon you to aid in protecting the realm's faithful.",
                    AcceptText = "Deliver the Trainer's letter to Captain Ryder in Humberton.",
                    MaxCount = 1,
                    MinLevel = 1,
                    MaxLevel = 50,
                    RewardMoney = 0,
                    RewardXP = 0,
                    RewardRP = 0,
                    FinishType = 1,
                    Type = 0,
                    StartTime = DateTime.UtcNow,
                    Creator = "Quest_TW_ChurchAid",
                    UUID = Quest_TW_ChurchAid.uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(Quest_TW_ChurchAid).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = Quest_TW_ChurchAid.QUEST_ID,
                    Description = "Speak with your Trainer in Camelot",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new Quest_TW_ChurchAid(dbQuest));
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize Quest_TW_ChurchAid: {ex.Message}", ex);
            }
        }

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Quest_TW_ChurchAid initialized");
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
            if (log.IsInfoEnabled)
                log.Info("Quest_TW_ChurchAid unloaded");
        }
    }
}