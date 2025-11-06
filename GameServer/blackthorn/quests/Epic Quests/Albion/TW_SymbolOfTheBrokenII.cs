using Discord;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.GS.PlayerClass;
using DOL.GS.Quests;
using DOL.GS.Trainer;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_SpeakWithClassTrainerAboutSymbol), Order = 1)]
    [QuestStep(typeof(Step_KillDathmulInSnowdonia), Order = 2)]
    [QuestStep(typeof(Step_GiveDustToLoremasterAlain), Order = 3)]
    [QuestStep(typeof(Step_KillShadeOfUtherPendragon), Order = 4)]
    [QuestStep(typeof(Step_ReturnToTrainerForReward), Order = 5)]
    public class Quest_TW_SymbolOfTheBrokenII : BlackthornQuest
    {
        //Traveler's Way -- Symbol of the Broken II
        public Quest_TW_SymbolOfTheBrokenII(DBRewardQuest dataQuest)
            : base(dataQuest)
        {

        }
        public Quest_TW_SymbolOfTheBrokenII(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {

        }

        public override string Story
        {
            get
            {
                return "Your class trainer at the Camelot Academy speaks of an ancient evil stirring in Snowdonia. " +
                       "A named Hollow Man called Dathmul haunts the region at night, leaving a trail of death in his wake. " +
                       "You must venture into the darkness to slay this creature and collect the cursed dust it carries. " +
                       "Bring this dust to Loremaster Alain in Camelot, who will reveal the next step in your quest: " +
                       "destroying the Shade of Uther Pendragon that haunts Stonehenge Barrows, a powerful spirit that " +
                       "threatens the very foundations of Albion's history.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "Your class trainer has tasked you with slaying Dathmul, a named Hollow Man in Snowdonia at night. " +
                       "Bring the dust to Loremaster Alain in Camelot, then destroy the Shade of Uther Pendragon in " +
                       "Stonehenge Barrows and return to your trainer for your reward.";
            }
        }

        public override bool CanObjectStartQuest(GameObject obj)
        {
            // Camelot City
            if (obj.CurrentRegionID != 10)
                return false;

            if (obj is MinstrelTrainer)
                return true;

            if (obj is WizardTrainer)
                return true;

            if (obj is SorcererTrainer)
                return true;

            return false;
        }

        public override bool CheckQuestQualification(GameObject giver, GamePlayer player)
        {
            if (!base.CheckQuestQualification(giver, player)) return false;

            bool hasCompletedSymbolOTB = false;
            foreach (AbstractQuest q in player.GetFinishedQuests())
            {
                if (q.Name == "Symbol of the Broken (Epic 8)" || (q is DQRewardQ dq && dq.ID == 8010))
                {
                    hasCompletedSymbolOTB = true;
                    return giver is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
                }
            }

            if (!hasCompletedSymbolOTB)
                return false;

            return false;
        }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            if (!this.GoalsCompleted()) return false;

            return npc is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }

        public override void AbortQuest()
        {
            base.AbortQuest();
            
            var dust = m_questPlayer.Inventory.GetFirstItemByID("quest_dathmul_dust", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (dust != null)
            {
                m_questPlayer.Inventory.RemoveItem(dust);
                m_questPlayer.Out.SendMessage($"The Cursed Dust has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
        }
    }

    public class Step_SpeakWithClassTrainerAboutSymbol : BlackthornQuestStep
    {
        public Step_SpeakWithClassTrainerAboutSymbol(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Speak to your class trainer at the Academy in Camelot.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)wArgs.CharacterClass.ID)
            {
                npc.SayTo(wArgs, $"Greetings, {wArgs.Name}. Dark tidings have reached the Academy. There is an [ancient evil] stirring in the shadows of Snowdonia.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)wArgs.CharacterClass.ID)
            {
                switch (args.Text)
                {
                    case "ancient evil":
                        npc.SayTo(wArgs, $"Reports speak of a named Hollow Man called [Dathmul] who emerges only at night, " +
                            $"stalking the lands of Snowdonia and leaving death in his wake.");
                        break;
                    case "Dathmul":
                        npc.SayTo(wArgs, $"Dathmul carries with him cursed dust from his unholy existence. You must travel to " +
                            $"Snowdonia and wait for [nightfall], then hunt down this creature and collect the dust he carries.");
                        break;
                    case "nightfall":
                        npc.SayTo(wArgs, $"Once you have slain Dathmul and collected the cursed dust, bring it to [Loremaster Alain] " +
                            $"in Camelot. He is an expert on such matters and will know what must be done next.");
                        break;
                    case "Loremaster Alain":
                        npc.SayTo(wArgs, $"Loremaster Alain can be found in Camelot City, studying ancient texts and artifacts. " +
                            $"He will recognize the significance of Dathmul's dust and guide you to your next task. " +
                            $"Be prepared, {wArgs.Name}, this quest will test your courage and resolve.");
                        this.Quest.AdvanceQuestStep();
                        break;
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }

    public class Step_KillDathmulInSnowdonia : BlackthornQuestStep
    {
        public Step_KillDathmulInSnowdonia(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Travel to Snowdonia and slay Dathmul, a named Hollow Man who appears at night. Collect the cursed dust.";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (args.Target.Name.ToLower().Contains("dathmul"))
            {
                var existingItem = player.Inventory.GetFirstItemByID("quest_dathmul_dust", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (existingItem == null)
                {
                    // Check inventory space first
                    if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                    {
                        player.Out.SendMessage("Your inventory is full! Clear space to receive the Cursed Dust of Dathmul.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_dathmul_dust");
                    if (itemTemplate != null)
                    {
                        GameInventoryItem dust = GameInventoryItem.Create(itemTemplate);

                        if (player.ReceiveItem(args.Target, dust))
                        {
                            // Quest will advance with OnGiveItemToPlayer event
                            return;
                        }
                        else
                        {
                            player.Out.SendMessage("Your inventory is full! The Cursed Dust has been dropped on the ground.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                            WorldInventoryItem groundItem = player.CreateItemOnTheGround(dust);
                            if (groundItem != null)
                            {
                                groundItem.AddOwner(player);
                            }
                        }
                    }
                }
            }
            base.OnKillMob(args);
        }

        public override void OnGiveItemToPlayer(ReceiveItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_dathmul_dust")
            {
                Player.Out.SendMessage("You have collected Cursed Dust from Dathmul's remains!", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnGiveItemToPlayer(args);
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_dathmul_dust")
            {
                Player.Out.SendMessage("You have collected Cursed Dust from Dathmul's remains!", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnLootItem(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name.ToLower().Contains("dathmul") && target is GameNPC;
        }
    }

    public class Step_GiveDustToLoremasterAlain : BlackthornQuestStep
    {
        public Step_GiveDustToLoremasterAlain(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Give the cursed dust to Loremaster Alain in Camelot City.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Loremaster Alain")
            {
                var dust = wArgs.Inventory.GetFirstItemByID("quest_dathmul_dust", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (dust != null)
                {
                    npc.SayTo(wArgs, $"Ah, you bring the cursed dust from Dathmul. Let me [examine] this closely...");
                }
                else
                {
                    npc.SayTo(wArgs, $"You seek my counsel, but I sense you do not yet possess what you need. " +
                        $"Return when you have slain Dathmul and collected his cursed dust.");
                }
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_SymbolOfTheBrokenII)) as Quest_TW_SymbolOfTheBrokenII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            if (npc.Name == "Loremaster Alain")
            {
                switch (args.Text)
                {
                    case "examine":
                        var dust = wArgs.Inventory.GetFirstItemByID("quest_dathmul_dust", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (dust != null)
                        {
                            npc.SayTo(wArgs, $"By the light! This dust carries a dark resonance... it's connected to something far more [sinister].");
                        }
                        break;
                    case "sinister":
                        npc.SayTo(wArgs, $"The curse within this dust originates from Stonehenge Barrows. There, a powerful shade, known as " +
                            $"the [Shade of Uther Pendragon] has been awakened and threatens our realm's very foundation.");
                        break;
                    case "Shade of Uther Pendragon":
                        npc.SayTo(wArgs, $"King Uther, Arthur's father, should rest in peace. But something has corrupted his spirit, " +
                            $"and it has become a menace to our adventurers. You must [destroy] this shade " +
                            $"to break the curse.");
                        break;
                    case "destroy":
                        var dustToRemove = wArgs.Inventory.GetFirstItemByID("quest_dathmul_dust", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (dustToRemove != null)
                        {
                            wArgs.Inventory.RemoveItem(dustToRemove);
                            wArgs.Out.SendMessage("Loremaster Alain takes the cursed dust for further study.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            
                            npc.SayTo(wArgs, $"I will analyze this dust while you venture to Stonehenge Barrows. The Shade of Uther Pendragon " +
                                $"awaits in the deepest chambers. Destroy it, and return to your class trainer for your [reward].");
                        }
                        break;
                    case "reward":
                        npc.SayTo(wArgs, $"Your class trainer will grant you appropriate rewards once the shade is destroyed. " +
                            $"Go now, Albion's future depends on your success!");
                        this.Quest.AdvanceQuestStep();
                        break;
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Loremaster Alain" && target is GameNPC;
        }
    }

    public class Step_KillShadeOfUtherPendragon : BlackthornQuestStep
    {
        public Step_KillShadeOfUtherPendragon(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Travel to Stonehenge Barrows and destroy the Shade of Uther Pendragon.";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            var player = this.Player;
            if (args.Target.Name.ToLower().Contains("shade of uther pendragon"))
            {
                player.Out.SendMessage("You have destroyed the Shade of Uther Pendragon! The curse is broken!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("Return to your class trainer at the Academy in Camelot for your reward.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnKillMob(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name.ToLower().Contains("shade of uther pendragon") 
                   && target is GameNPC;
        }
    }

    public class Step_ReturnToTrainerForReward : BlackthornQuestStep
    {
        public Step_ReturnToTrainerForReward(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Return to your class trainer at the Academy in Camelot City for your reward.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)wArgs.CharacterClass.ID)
            {
                npc.SayTo(wArgs, $"Welcome back, {wArgs.Name}! I have heard of your [victory] over the Shade of Uther Pendragon. " +
                    $"The Academy is most impressed with your accomplishments.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            var currentQuest = wArgs.IsDoingQuest(typeof(Quest_TW_SymbolOfTheBrokenII)) as Quest_TW_SymbolOfTheBrokenII;
            if (currentQuest == null || currentQuest.CurrentGoal != this)
                return;

            if (npc is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)wArgs.CharacterClass.ID)
            {
                switch (args.Text)
                {
                    case "victory":
                        npc.SayTo(wArgs, $"You have proven yourself a true champion of Albion. By slaying Dathmul and destroying " +
                            $"the Shade of Uther Pendragon, you have prevented a great calamity. Please accept this [reward] " +
                            $"as a token of the Academy's gratitude.");
                        break;
                    case "reward":
                        npc.SayTo(wArgs, $"Your journey through darkness has made you stronger. May these items serve you well " +
                            $"in your future adventures. The Academy will always remember your courage and dedication.");
                        this.Quest.AdvanceQuestStep();
                        break;
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }
}