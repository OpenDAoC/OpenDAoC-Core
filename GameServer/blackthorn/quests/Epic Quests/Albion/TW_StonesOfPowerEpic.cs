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

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_TalkToLundeg), Order = 1)]
    [QuestStep(typeof(Step_TalkToBlineTengit), Order = 2)]
    [QuestStep(typeof(Step_KillSpider), Order = 3)]
    [QuestStep(typeof(Step_ReturnToLundeg), Order = 4)]
    
    public class Quest_TW_StonesOfPower : BlackthornQuest
    {
        //Traveler's Way -- Stones of Power
        public Quest_TW_StonesOfPower(DBRewardQuest dataQuest)
            : base(dataQuest)
        {

        }
        public Quest_TW_StonesOfPower(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {

        }
        public override string Story
        {
            get
            {
                return $"Your guild master has received troubling news from Lundeg Tranyth in Camelot Hills. Spiders in the South Black Mountains have been hoarding strange relics, one of which is a rare and hidden Eye. " +
                    $"Lundeg has asked you to travel to Humberton and speak with Bline Tengit. " +
                    $"Follow his instructions to find the spiders beneath the boar markings on the hillside. These can be reached by crossing the dual bridge near Ludlow and turning right, " +
                    $"Defeat one of these spiders and recover the Eye. " +
                    $"Return it to Lundeg in Cotswold to receive a reward and to ready yourself for the challenges of the next adventure.";

            }
        }
        public override string QuestLogDescription
        {
            get
            {
                return "Strange relics have been discovered in the South Black Mountains, guarded by giant spiders beneath the boar-marked hills. At Lundeg Tranyth’s request, you must speak with Bline Tengit in Humberton, track down the spiders and recover the Eye.";
            }
        }

        // This method is called when the quest is being offered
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

            return giver is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            if (!this.GoalsCompleted()) return false;

            return npc.Name == "Lundeg Tranyth" && npc is GameNPC;
        }
        public override void AbortQuest()
        {
            base.AbortQuest();
            var item = m_questPlayer.Inventory.GetFirstItemByID("quest_hidden_eye", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (item != null)
            {
                m_questPlayer.Inventory.RemoveItem(item);
                m_questPlayer.Out.SendMessage($"The Hidden Eye has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
        }
    }
    public class Step_TalkToLundeg : BlackthornQuestStep
    {
        public Step_TalkToLundeg(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Travel to Lundeg Tranyth in Cotswold.";
            }
        }
        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (wArgs.CharacterClass is ClassWizard && npc is WizardTrainer
                 || wArgs.CharacterClass is ClassSorcerer && npc is SorcererTrainer
                 || wArgs.CharacterClass is ClassMinstrel && npc is MinstrelTrainer)
            {
                npc.SayTo(wArgs, $"Greetings {wArgs.Name}, head to Cotswold and speak with Lundeg Tranyth, he will give you more instructions than I can do.");
            }

            if (npc.Name == "Lundeg Tranyth")
            {
                npc.SayTo(wArgs, $"Ah, you’ve come about the relic. Good. Travel to Humberton and seek out Bline Tengit. He can be found in a house near the Bindstone. He will tell you how to reach the boar-marked hills in the South Black Mountains, where the spiders guard the Hidden Eye. Bring it back to me quickly, for such things rarely remain in mortal hands for long.");
                this.Quest.AdvanceQuestStep();
            }
        }
        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Lundeg Tranyth";
        }
    }

    public class Step_TalkToBlineTengit : BlackthornQuestStep
    {
        public Step_TalkToBlineTengit(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Speak with Bline Tengit in Humberton Village.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Bline Tengit")
            {
                npc.SayTo(wArgs, $"So, you\\’re after the [Hidden Eye], eh? Then listen well. " +
                    $"From Humberton, ride toward Ludlow until you reach the dual bridge. Cross it, then turn right along the hillside. " +
                    $"Keep going until you find the boar markings carved into the rock beneath them, the spiders make their nest. " +
                    $"Those are the ones you want. Take the Eye from one of them and hurry back before the forest swallows the trail.");
            }
        }
        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Bline Tengit")
            {
                switch (args.Text)
                {
                    case "Hidden Eye":
                        npc.SayTo(wArgs, $"The fate of the realm may rest on it, but you must go now, {wArgs.Name}! Bring me that Eye before the shadows claim it!");
                        this.Quest.AdvanceQuestStep();
                        break;
                }
            }
        }
        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Bline Tengit";
        }
    }

    public class Step_KillSpider : BlackthornQuestStep
    {
        public Step_KillSpider(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Kill giant spiders under the boar markings past Ludlow’s dual bridge.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Bline Tengit")
            {
                npc.SayTo(wArgs, $"The fate of the realm may rest on it, but you must go now, {wArgs.Name}! Bring me that Eye before the shadows claim it!");
            }
            else if (npc.Name == "Lundeg Tranyth")
            {
                npc.SayTo(wArgs, $"Have you spoken with Bline Tengit in Humberton yet? He holds the knowledge you’ll need to find the spiders’ lair, without his guidance, the Hidden Eye will remain lost.");
            }
        }
        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            if (args.Target.Name == "giant spider")
            {
                var random = Util.Random(1, 3);
                switch (random)
                {
                    case 1:
                        args?.Target.Say("You dare seek my Eye, mortal?");
                        break;
                    case 2:
                        args?.Target.Say("The web binds you to your doom!");
                        break;
                    case 3:
                        args?.Target.Say("My precious sight... fading!");
                        
                        var player = this.Player;
                        if (player != null)
                        {
                            var existingItem = player.Inventory.GetFirstItemByID("quest_hidden_eye", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                            if (existingItem == null)
                            {
                                DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_hidden_eye");
                                if (itemTemplate != null)
                                {
                                    GameInventoryItem item = GameInventoryItem.Create(itemTemplate);

                                    if (player.ReceiveItem(args.Target, item))
                                    {
                                        // Quest will advance with OnGiveItemToPlayer event
                                        return;
                                    }
                                    else
                                    {
                                        player.Out.SendMessage("Your inventory is full! The Hidden Eye has been dropped on the ground.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                                        
                                        WorldInventoryItem groundItem = player.CreateItemOnTheGround(item);
                                        if (groundItem != null)
                                        {
                                            groundItem.AddOwner(player);
                                        }
                                    }
                                }
                            }
                        }
                        break;
                }
            }
        }
        public override void OnGiveItemToPlayer(ReceiveItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_hidden_eye")
            {
                Player.Out.SendMessage("You have received the Hidden Eye.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnGiveItemToPlayer(args);
        }
        public override void OnLootItem(LootItemEventArgs args)
        {
            Player.Out.SendMessage($"DEBUG: Looted item ID: {args.Item.Id_nb}", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (args.Item.Id_nb == "quest_hidden_eye")
            {
                Player.Out.SendMessage("You have received the Hidden Eye.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnLootItem(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Lundeg Tranyth";
        }

    }

    public class Step_ReturnToLundeg : BlackthornQuestStep
    {
        public Step_ReturnToLundeg(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Return to Lundeg Tranyth in Cotswold.";
            }
        }
        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Lundeg Tranyth")
            {
                npc.SayTo(wArgs, $"Tell me, have you brought news of the giant spiders? Did you manage to [claim] the Hidden Eye? This relic is vital, show it to me.");
            }
            else if (npc.Name == "Bline Tengit")
            {
                npc.SayTo(wArgs, $"You have spoken with Lundeg Tranyth in Cotswold yet? He needs to know about your success. He will reward you for your efforts.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Lundeg Tranyth")
            {
                switch (args.Text)
                {
                    case "claim":
                        // Check if player actually has the Hidden Eye
                        var item = wArgs.Inventory.GetFirstItemByID("quest_hidden_eye", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (item != null)
                        {
                            npc.SayTo(wArgs, $"Excellent! You've done well to retrieve the Hidden Eye. This will help protect our lands from the creeping darkness. Take this as a token of our gratitude. Prepare yourself, for greater challenges await.");
                            wArgs.Inventory.RemoveItem(item);
                            wArgs.Out.SendMessage("The Hidden Eye has been taken by Lundeg Tranyth.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                            this.Quest.AdvanceQuestStep();
                        }
                        else
                        {
                            npc.SayTo(wArgs, $"You speak of claiming the Hidden Eye, but I don't see it in your possession. Return when you have actually retrieved it from the spiders.");
                        }
                        break;
                }
            }
        }
    }

}
