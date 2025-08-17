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
    [QuestStep(typeof(Step_TalkClassTrainer), Order = 1)]
    [QuestStep(typeof(Step_TalkToSageNelson), Order = 2)]
    [QuestStep(typeof(Step_TalkToSageLissa), Order = 3)]
    [QuestStep(typeof(Step_TalkToSageCrystal), Order = 4)]
    [QuestStep(typeof(Step_ReturnToClassTrainer), Order = 5)]
    public class Quest_TW_Wisdom : BlackthornQuest
    {
        //Traveler's Way -- Wisdom
        public Quest_TW_Wisdom(DBRewardQuest dataQuest)
            : base(dataQuest)
        {

        }
        public Quest_TW_Wisdom(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {

        }
        public override string Story
        {
            get
            {
                return $"Your class trainer of the Camelot Academy has entrusted you with an ancient tome discovered near Stonehenge, its words written in three forgotten tongues. " +
                       $"Travel east into Camelot Hills to the guard tower near Prydwen Keep and present the book to Sage Nelson. " +
                       $"Follow her direction to Sage Lissa at the tower south of Ludlow, then to Sage Crystal at the right hand tower beyond the northern bridge. " +
                       $"Answer her riddle to complete the translation, then return the tome to your class trainer in Camelot for your reward.";


            }
        }
        public override string QuestLogDescription
        {
            get
            {
                return "Your class trainer has given you an ancient tome written in three forgotten tongues. Deliver it to Sage Nelson, Sage Lissa, and Sage Crystal, answer the final riddle, and return the book to him in Camelot.";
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

            bool hasCompletedStonesOfPower = false;
            foreach (AbstractQuest q in player.GetFinishedQuests())
            {
                if (q.Name == "Traveler\'s Way - Stones of Power (Epic 1)" || (q is DQRewardQ dq && dq.ID == 8002))
                {
                    hasCompletedStonesOfPower = true;
                    return giver is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
                }
            }

            if (!hasCompletedStonesOfPower)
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
            var item = m_questPlayer.Inventory.GetFirstItemByID("quest_ancient_book", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (item != null)
            {
                m_questPlayer.Inventory.RemoveItem(item);
                m_questPlayer.Out.SendMessage($"The Lemnian Manuscript has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
        }
    }
    public class Step_TalkClassTrainer : BlackthornQuestStep
    {
        public Step_TalkClassTrainer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Speak to your class trainer in the Academy in Camelot.";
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
                npc.SayTo(wArgs, $"Well met. You look like things are a bit slow and you are in need of some extra coin. How would you like [something to do]?");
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
                    case "something to do":
                        npc.SayTo(wArgs, $"I require the use of your brain more than the use of your brawn today. A few days ago, an ancient book was uncovered near Stonehenge. " +
                            $"Whoever wrote this book must have been wise.\n");
                        npc.SayTo(wArgs, $"It seems to be written in three languages and I can not seem to untangle the words within. " +
                            $"I do know of three women that can. [Three sages] were dispatched to study the weather at three towers.");                       
                        break;
                    case "Three sages":
                        npc.SayTo(wArgs, $"Each of them is also a master of three different, [ancient languages]. I know enough to figure out what the language is, but understanding it is a different matter.");
                        break;
                    case "ancient languages":
                        npc.SayTo(wArgs, $"You must first find the tower in Camelot Hills that Sage Nelson has been assigned to. She has studied the Lemnian tongue, spoken on the island of Lemnos. She will tell you the location of the [other two].");
                        break;
                    case "other two":
                        npc.SayTo(wArgs, $"The other two sages are at different towers. Just take the book to them and let them have a look at it. I still know not what puzzled them about the [weather] there.");
                        break;
                    case "weather":
                        npc.SayTo(wArgs, $"The academy has decided to watch the weather in hopes of someday, being able to see into the future and know if it will rain in a few days. What a daft notion. [About that book]...");
                        break;
                    case "About that book":
                        var player = this.Player;
                        if (player == null)
                            return;

                        DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_ancient_book");
                        if (itemTemplate != null)
                        {
                            GameInventoryItem item = GameInventoryItem.Create(itemTemplate);
                            if (player.ReceiveItem(player, item))
                            {
                                npc.SayTo(Player, $"Ok, run through Camelot and take a right at the end of the street through Cotswold Village. Keep running a short while until you see a guard tower. Talk to Sage Nelson. Follow the prompts until she asks to see the book. Give her the book. She mumbles on a little then gives you the book back.");
                            }
                            else
                            {
                                npc.SayTo(wArgs, $"Your bags seem quite full, {wArgs.Name}. Make some space and return to me for the ancient tome.");
                            }
                        }
                        break;

                }
            }
        }

        public override void OnGiveItemToPlayer(ReceiveItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_ancient_book")
            {
                Player.Out.SendMessage("You have received the \"The Lemnian Manuscript\".", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnGiveItemToPlayer(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)player.CharacterClass.ID;
        }
    }

    public class Step_TalkToSageNelson : BlackthornQuestStep
    {
        public Step_TalkToSageNelson(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Give the book to Sage Nelson at the guard tower near Cotswold Village.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Sage Nelson")
            {
                npc.SayTo(wArgs, $"Greetings, adventurer. I see you have brought the ancient tome, let me [examine] it closely.\n");
            }

            if (npc is GameTrainer trainer && trainer.TrainedClass == (eCharacterClass)wArgs.CharacterClass.ID)
            {
                npc.SayTo(wArgs, $"Ok, run through Camelot and take a right at the end of the street through Cotswold Village. Keep running a short while until you see a guard tower. Talk to Sage Nelson. Follow the prompts until she asks to see the book. Give her the book. She mumbles on a little then gives you the book back.");
            }
        }
        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Sage Nelson")
            {
                switch (args.Text)
                {
                    case "examine":
                        npc.SayTo(wArgs, $"The Lemnian script is faint, but I can make out fragments. This [language] is spoken only on the island of Lemnos.\n");
                        break;
                    case "language":
                        var book = wArgs.Inventory.GetFirstItemByID("quest_ancient_book", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (book != null)
                        {
                            npc.SayTo(wArgs, $"I must pass this on to Sage Lissa at the tower south of Ludlow. Take the book to her and let her study it.\n");
                            this.Quest.AdvanceQuestStep();
                        }
                        else
                        {
                            npc.SayTo(wArgs, $"I cannot proceed without examining the ancient tome. Please bring it to me first.");
                        }
                        break;
                }
            }
        }
        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Sage Nelson";
        }
    }

    public class Step_TalkToSageLissa : BlackthornQuestStep
    {
        public Step_TalkToSageLissa(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Give the ancient tome to Sage Lissa at the tower south of Ludlow.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Sage Lissa")
            {
                var book = wArgs.Inventory.GetFirstItemByID("quest_ancient_book", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (book != null)
                {
                    npc.SayTo(wArgs, $"This ancient tome holds fragments of forgotten knowledge, but the script is layered in riddles. " +
                    $"Only by passing it to Sage Crystal at the northern tower can we hope to [unravel its full meaning].");
                }
                else
                {
                    npc.SayTo(wArgs, $"I cannot proceed without examining the ancient tome. Please bring it to me first.");
                }
            }
            else if (npc.Name == "Sage Nelson")
            {
                npc.SayTo(wArgs, $"Have you visited Sage Lissa at the tower south of Ludlow yet? She holds the knowledge needed to unravel more of the tome\'s secrets.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Sage Lissa")
            {
                switch (args.Text)
                {
                    case "unravel its full meaning":
                        var book = wArgs.Inventory.GetFirstItemByID("quest_ancient_book", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (book != null)
                        {
                            npc.SayTo(wArgs, $"Sage Crystal at the northern tower is a master of the ancient runes. " +
                            $"Take the tome to him, and perhaps he will shed light on the riddles within.");
                            this.Quest.AdvanceQuestStep();
                                                }
                        else
                        {
                            npc.SayTo(wArgs, $"I cannot proceed without examining the ancient tome. Please bring it to me first.");
                        }
                        break;
                }
            }
        }

        public override void OnGiveItemToNPC(ReceiveItemEventArgs args)
        {
            if (args.Source is not BTPlayer player) 
                return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Sage Lissa")
            {
                npc.SayTo(player, $"This ancient tome holds fragments of forgotten knowledge, but the script is layered in riddles. " +
                           $"Only by passing it to Sage Crystal at the northern tower can we hope to unravel its full meaning.");
                npc.SayTo(player, $"Sage Crystal at the northern tower is a master of the ancient runes. " +
                           $"Take the tome to him, and perhaps he will shed light on the riddles within.");
                this.Quest.AdvanceQuestStep();
            }
            base.OnGiveItemToNPC(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Sage Lissa";
        }

    }

    public class Step_TalkToSageCrystal : BlackthornQuestStep
    {
        private const string RIDDLE_KEY = "WISDOM_RIDDLE_NUMBER";
        private readonly Dictionary<int, string[]> riddleAnswers = new Dictionary<int, string[]>
        {
            // riddle number and possible answers
            { 1, new[] { "book", "tome", "diary", "journal", "novel", "books" } },
            { 2, new[] { "stars", "star", "constellation", "night sky" } },
            { 3, new[] { "shoes", "boots", "footwear", "shoe" } }
        };

        public Step_TalkToSageCrystal(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Give the tome to Sage Crystal at the tower north of Ludlow.";
            }
        }
        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Sage Crystal")
            {
                // Prüfen, ob der Spieler bereits ein Rätsel erhalten hat
                int riddleNumber = wArgs.TempProperties.GetProperty<int>(RIDDLE_KEY, 0);
                
                if (riddleNumber > 0)
                {
                    // Der Spieler hat bereits ein Rätsel erhalten, wiederholen wir es
                    switch (riddleNumber)
                    {
                        case 1:
                            npc.SayTo(wArgs, "\"A hundred brothers lie next to each other, each with different words. Never can they speak their thoughts, only another's voice. I hold them together, bound as one we are.\"");
                            break;
                        case 2:
                            npc.SayTo(wArgs, "\"I am that which can only be seen in darkness, watching like spirits past. Casting no shadow yet forever lit, masked by the sun.\"");
                            break;
                        case 3:
                            npc.SayTo(wArgs, "\"I follow you wherever you roam, Silent steps on paths unknown. Worn and weathered, yet I hold true, Without me, you\'d walk bare and blue.\"");
                            break;
                    }
                    npc.SayTo(wArgs, "Speak your answer aloud, and I shall hear your wisdom.");
                }
                else
                {
                    // Normale Begrüßung
                    npc.SayTo(wArgs, $"Greetings, {wArgs.Name}. I am {npc.Name}, keeper of ancient knowledge. " +
                                     $"Do you bring something to me, or who sends you on this [journey]?");
                }
            }
            else if (npc.Name == "Sage Lissa")
            {
                npc.SayTo(wArgs, $"You have spoken with Sage Crystal at the northern tower yet? She has the knowledge needed to unravel more of the tome\'s secrets.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Sage Crystal")
            {
                switch (args.Text)
                {
                    case "journey":
                        npc.SayTo(wArgs, $"Ah, you have the ancient tome at last. I see it holds [secrets] hidden deep within.");
                        
                        break;
                    case "secrets":
                        npc.SayTo(wArgs, $"Before I can help you unlock its meaning, you must [answer this riddle].");
                        
                        break;
                    case "answer this riddle":
                        // Check if player already has a riddle assigned
                        int existingRiddle = wArgs.TempProperties.GetProperty<int>(RIDDLE_KEY, 0);
                        
                        // If no riddle assigned yet, generate a new one
                        if (existingRiddle == 0)
                        {
                            var random = Util.Random(1, 3);
                            wArgs.TempProperties.SetProperty(RIDDLE_KEY, random);
                            existingRiddle = random;
                        }

                        // Show the riddle based on the existing or newly assigned number
                        switch (existingRiddle)
                        {
                            case 1:
                                // Answer: book
                                npc.SayTo(wArgs, "\"A hundred brothers lie next to each other, each with different words. Never can they speak their thoughts, only another's voice. I hold them together, bound as one we are.\"");
                                npc.SayTo(wArgs, "What is your answer?");
                                break;
                            case 2:
                                // Answer: stars
                                npc.SayTo(wArgs, "\"I am that which can only be seen in darkness, watching like spirits past. Casting no shadow yet forever lit, masked by the sun.\"");
                                npc.SayTo(wArgs, "What is your answer?");
                                break;
                            case 3:
                                // Answer: shoes
                                npc.SayTo(wArgs, "\"I follow you wherever you roam, Silent steps on paths unknown. Worn and weathered, yet I hold true, Without me, you\'d walk bare and blue.\"");
                                npc.SayTo(wArgs, "What is your answer?");
                                break;
                        }
                        
                        break;
                }
            }
        }

        public override void OnGiveItemToNPC(ReceiveItemEventArgs args)
        {
            if (args.Source is not BTPlayer player) 
                return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Sage Crystal" && args.Item.Name.Contains("tome") || args.Item.Name.Contains("book"))
            {
                npc.SayTo(player, "Ah, the ancient tome! Let me examine this curious text.");
                npc.SayTo(player, "Before I can help unlock its meaning, you must prove your wisdom by answering a riddle.");
                
                var random = Util.Random(1, 3);
                player.TempProperties.SetProperty(RIDDLE_KEY, random);
                
                switch (random)
                {
                    case 1:
                        npc.SayTo(player, "\"A hundred brothers lie next to each other, each with different words. Never can they speak their thoughts, only another's voice. I hold them together, bound as one we are.\"");
                        break;
                    case 2:
                        npc.SayTo(player, "\"I am that which can only be seen in darkness, watching like spirits past. Casting no shadow yet forever lit, masked by the sun.\"");
                        break;
                    case 3:
                        npc.SayTo(player, "\"I follow you wherever you roam, Silent steps on paths unknown. Worn and weathered, yet I hold true, Without me, you\\'d walk bare and blue.\"");
                        break;
                }
                npc.SayTo(player, "Speak your answer aloud, and I shall hear your wisdom.");
            }
            
            base.OnGiveItemToNPC(args);
        }

        public override void OnSay(SayEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name != "Sage Crystal")
                return;

            int riddleNumber = wArgs.TempProperties.GetProperty<int>(RIDDLE_KEY, 0);

            if (riddleNumber == 0)
            {
                base.OnSay(args);
                return;
            }

            string playerAnswer = args.Text.ToLower().Trim();

            if (riddleAnswers.ContainsKey(riddleNumber) &&
                riddleAnswers[riddleNumber].Contains(playerAnswer))
            {
                // correct answer
                npc.SayTo(wArgs, "Correct! Your wisdom is evident. The ancient tome's mysteries yield to your understanding.");
                npc.SayTo(wArgs, "The three tongues now speak as one, revealing wisdom of ages past. Return to your mentor with this knowledge.");
                this.Quest.AdvanceQuestStep();
            }          
            else
            {
                // wrong answer
                npc.SayTo(wArgs, "That is not the answer I seek. Try again with a different answer.");
                
                // Repeat the riddle to help the player
                switch (riddleNumber)
                {
                    case 1:
                        npc.SayTo(wArgs, "\"A hundred brothers lie next to each other, each with different words. Never can they speak their thoughts, only another's voice. I hold them together, bound as one we are.\"");
                        break;
                    case 2:
                        npc.SayTo(wArgs, "\"I am that which can only be seen in darkness, watching like spirits past. Casting no shadow yet forever lit, masked by the sun.\"");
                        break;
                    case 3:
                        npc.SayTo(wArgs, "\"I follow you wherever you roam, Silent steps on paths unknown. Worn and weathered, yet I hold true, Without me, you\\'d walk bare and blue.\"");
                        break;
                }
            }

            base.OnSay(args);
        }
        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Sage Crystal";
        }
    }

    public class Step_ReturnToClassTrainer : BlackthornQuestStep
    {
        public Step_ReturnToClassTrainer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Return to the Academy in Camelot City and speak to your class trainer.";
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
                var book = wArgs.Inventory.GetFirstItemByID("quest_ancient_book", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (book != null)
                {
                    npc.SayTo(wArgs, $"Welcome back {wArgs.Name}, glad to see you again. Did you find the [answer] about the ancient tome?\n");
                }
                else
                {
                    npc.SayTo(wArgs, $"Welcome back {wArgs.Name}, glad to see you again. Do you still have the ancient tome?\n");
                }
            }

            if (npc.Name == "Sage Crystal")
            {
                npc.SayTo(wArgs, $"Have you returned to your class trainer in Camelot City already? They will be eager to hear of the knowledge you have gained.");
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
                    case "answer":
                        // Check if player actually has the book
                        var book = wArgs.Inventory.GetFirstItemByID("quest_ancient_book", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (book != null)
                        {
                            npc.SayTo(wArgs, $"Remarkable! The three sages were able to decipher the ancient tome? This is valuable knowledge indeed.");
                            npc.SayTo(wArgs, $"The book contains wisdom from the early days of our realm. It speaks of forgotten magical techniques that could prove useful in your training.");
                            npc.SayTo(wArgs, $"The academy will study it further, but your intellect and perseverance in solving the final riddle show you are worthy of advancement. Take this as a token of appreciation for your service to the realm.");

                            wArgs.Inventory.RemoveItem(book);
                            wArgs.Out.SendMessage($"The Lemnian Manuscript has been given to {npc.Name}.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                            this.Quest.AdvanceQuestStep();
                        }
                        else
                        {
                            npc.SayTo(wArgs, $"You speak of answers and riddles, but where is the ancient tome? I cannot complete your training without examining the translated manuscript.");
                        }
                        break;
                }
            }
        }
    }

}
