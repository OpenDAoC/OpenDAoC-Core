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
    [QuestStep(typeof(Step_SpeakWithVismer), Order = 1)]
    [QuestStep(typeof(Step_SlayRomanLegionnaire), Order = 2)]
    [QuestStep(typeof(Step_SlayDruid), Order = 3)]
    [QuestStep(typeof(Step_ReturnToVismer), Order = 4)]
    [QuestStep(typeof(Step_SpeakWithMasterFerowl), Order = 5)]
    [QuestStep(typeof(Step_CompleteLaMortiParla), Order = 6)]
    public class Quest_TW_LaMortiParla : BlackthornQuest
    {
        //Traveler's Way -- La Morti Parla
        public Quest_TW_LaMortiParla(DBRewardQuest dataQuest)
            : base(dataQuest)
        {

        }
        public Quest_TW_LaMortiParla(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {

        }
        public override string Story
        {
            get
            {
                return $"Master Vismer of Camelot sets you upon the path of La Morti Parla, sending you to the broken bridge in Salisbury Plains where Roman legionnaires still march. " +
                       $"From one you gather the dust of bone, and bring it back to his hand. " +
                       $"He then directs you south of West Downs to a druid ring, where at dawn Druids rise in chant. " +
                       $"From one you claim a single eye, glimmering with their old power. " +
                       $"Vismer bids you speak with Master Ferowl in Cotswold, who lends the words to bind dust and eye. " +
                       $"Returning to Camelot, Vismer weaves relics and rite into shadow, and places La Morti Parla in your grasp, the Scura Tragedia drawing you deeper into its dark design.";
            }
        }
        public override string QuestLogDescription
        {
            get
            {
                return "Vismer asks you to slay a Roman legionnaire for its bone dust, then take a druid’s eye from the druid ring south of West Downs. Bring both to him, speak with Master Ferowl in Cotswold, and return to complete La Morti Parla.";
            }
        }

        // This method is called when the quest is being offered
        public override bool CanObjectStartQuest(GameObject obj)
        {
            // Camelot City
            return obj.CurrentRegionID == 10 && obj is GameNPC && obj.Name == "Master Vismer";
        }
        public override bool CheckQuestQualification(GameObject giver, GamePlayer player)
        {
            if (!base.CheckQuestQualification(giver, player)) return false;

            bool hasCompletedScuraTragedia = false;
            foreach (AbstractQuest q in player.GetFinishedQuests())
            {
                if (q.Name == "Scura Tragedia (Epic 3)" || (q is DQRewardQ dq && dq.ID == 8005))
                {
                    hasCompletedScuraTragedia = true;
                    return giver.Name == "Master Vismer" && giver is GameNPC;
                }
            }

            if (!hasCompletedScuraTragedia)
                return false;

            return false;
        }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            if (!this.GoalsCompleted()) return false;

            return npc.Name == "Master Vismer" && npc is GameNPC;
        }

        public override void AbortQuest()
        {
            base.AbortQuest();
            var item = m_questPlayer.Inventory.GetFirstItemByID("quest_roman_skeleton_dust", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            var druiditem = m_questPlayer.Inventory.GetFirstItemByID("quest_druids_eye", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (item != null)
            {
                m_questPlayer.Inventory.RemoveItem(item);
                m_questPlayer.Out.SendMessage($"The Roman Skeleton Dust has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
            if(druiditem != null)
            {
                m_questPlayer.Inventory.RemoveItem(druiditem);
                m_questPlayer.Out.SendMessage($"The Druid's Eye has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
        }
    }
    public class Step_SpeakWithVismer : BlackthornQuestStep
    {
        public Step_SpeakWithVismer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Speak with Master Vismer in Camelot City.";
            }
        }
        
        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Master Vismer")
            {
                npc.SayTo(wArgs, $"Ah, {wArgs.Name}. The shadows grow deeper, and darker paths must be walked. " +
                                 $"You have proven yourself with Scura Tragedia, but now comes a greater trial. " +
                                 $"Are you prepared to walk the way of [La Morti Parla]?");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Master Vismer")
            {
                switch (args.Text)
                {
                    case "La Morti Parla":
                        npc.SayTo(wArgs, $"'The Death Speaks' - an ancient rite that binds the essence of the departed to our will. " +
                                         $"But first, we need the [components] for this dark craft.");
                        break;
                        
                    case "components":
                        npc.SayTo(wArgs, $"Two relics of power are required. First, the dust of ancient bone from a Roman legionnaire. " +
                                         $"Travel to the broken bridge in Salisbury Plains where the dead still march. " +
                                         $"Slay one of these spectral warriors and gather their [bone dust].");
                        break;
                        
                    case "bone dust":
                        npc.SayTo(wArgs, $"The Romans who fell there are bound by their duty, even in death. " +
                                         $"Their bone dust carries the echo of their discipline and will serve our purpose well. " +
                                         $"When you have claimed it, return to me and I shall guide you to the next component.");
                        this.Quest.AdvanceQuestStep();
                        break;    
                }
            }
        }
        
        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Master Vismer" && target is GameNPC;
        }
    }

    public class Step_SlayRomanLegionnaire : BlackthornQuestStep
    {
        public Step_SlayRomanLegionnaire(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Get bone dust from Salisbury Plains legionnaires nearby broken bridge for Vismer.";  
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Master Vismer")
            {
                var item = wArgs.Inventory.GetFirstItemByID("quest_roman_skeleton_dust", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (item != null)
                {
                    npc.SayTo(wArgs, $"Excellent! You have gathered the bone dust from the ancient legionnaire. " +
                                     $"The essence of Roman discipline and duty now serves our [dark purpose].");
                }
                else
                {
                    npc.SayTo(wArgs, $"You must travel to the broken bridge in Salisbury Plains where the Roman dead still march. " +
                                     $"Slay one of these spectral warriors and gather their bone dust.");
                }
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Master Vismer")
            {
                switch (args.Text)
                {
                    case "dark purpose":
                        // Check if player actually has the bone dust before advancing
                        var boneDust = wArgs.Inventory.GetFirstItemByID("quest_roman_skeleton_dust", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (boneDust != null)
                        {
                            npc.SayTo(wArgs, $"Indeed. But the bone dust alone is not enough. We require a second component, " +
                                             $"the eye of a Druid. When you have both relics, return to me and we shall proceed.");                      
                            this.Quest.AdvanceQuestStep();
                        }
                        else
                        {
                            npc.SayTo(wArgs, $"You speak of dark purposes, but where is the bone dust I requested? " +
                                             $"Return when you have gathered it from the Roman legionnaires.");
                        }
                        break;
                }
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            if (args.Target.Name.ToLower().Contains("skeletal centurion") || 
                args.Target.Name.ToLower().Contains("skeletal legionnaire"))
            {
                var random = Util.Random(1, 10);
                switch (random)
                {
                    case 1:
                        args?.Target.Say("My duty... eternal...");
                        break;
                    case 2:
                        args?.Target.Say("The Empire... still stands...");
                        break;
                    case 3:
                        args?.Target.Say("Glory to Caesar... always...");
                        break;
                    case 4:
                        args?.Target.Say("The Legion... never dies...");
                        break;
                    case 5:
                        args?.Target.Say("Ave... Roma... eternal...");
                        break;
                    case 6:
                        args?.Target.Say("My shield... my brothers...");
                        break;
                    case 7:
                        args?.Target.Say("Victory or death... chosen...");
                        break;
                    case 8:
                        args?.Target.Say("The eagles... still soar...");
                        break;
                    case 9:
                        args?.Target.Say("Discipline... beyond the grave...");
                        break;
                    case 10:
                        args?.Target.Say("For Rome... even in death...");

                        // Give the bone dust to the player
                        var player = this.Player;
                        if (player != null)
                        {
                            var existingItem = player.Inventory.GetFirstItemByID("quest_roman_skeleton_dust", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                            if (existingItem == null) // Only give if they don't have one
                            {
                                // Check inventory space first
                                if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                                {
                                    player.Out.SendMessage("Your inventory is full! Clear space to receive the Roman Skeleton Dust.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                                    return;
                                }

                                DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_roman_skeleton_dust");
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
                                        player.Out.SendMessage("Your inventory is full! The Roman Skeleton Dust has been dropped on the ground.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                                        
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
            if (args.Item.Id_nb == "quest_roman_skeleton_dust")
            {
                Player.Out.SendMessage("You have gathered the Roman Skeleton Dust from the fallen legionnaire.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
            base.OnGiveItemToPlayer(args);
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_roman_skeleton_dust")
            {
                Player.Out.SendMessage("You have gathered the Roman Skeleton Dust from the fallen legionnaire.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }
            base.OnLootItem(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Master Vismer" && target is GameNPC;
        }
    }

    public class Step_SlayDruid : BlackthornQuestStep
    {
        public Step_SlayDruid(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return "Slay druids at the druid ring south of West Downs for a Druid's eye.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Master Vismer")
            {
                npc.SayTo(wArgs, $"Very good, you have found the first relic. You must now travel south of West Downs to the druid ring. At dawn, the druids " +
                                 $"rise in ancient chant. Slay one and claim their eye, it holds the power we need.");
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            if (args.Target.Name.ToLower().Contains("druidid spirit") ||
                args.Target.Name.ToLower().Contains("druidid sacrificer") ||
                args.Target.Name.ToLower().Contains("druid"))
            {
                var random = Util.Random(1, 6);
                switch (random)
                {
                    case 1:
                        args?.Target.Say("The sacred grove remembers");
                        break;
                    case 2:
                        args?.Target.Say("Mother Earth calls me home");
                        break;
                    case 3:
                        args?.Target.Say("The oak's wisdom fades");
                        break;
                    case 4:
                        args?.Target.Say("By moonlight and starfire I fall");
                        break;
                    case 5:
                        args?.Target.Say("The ancient stones weep");
                        break;
                    case 6:
                        args?.Target.Say("My eye sees beyond the veil");

                        var player = this.Player;
                        if (player != null)
                        {
                            var existingItem = player.Inventory.GetFirstItemByID("quest_druids_eye", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                            if (existingItem == null)
                            {
                                if (!player.Inventory.IsSlotsFree(1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                                {
                                    player.Out.SendMessage("Your inventory is full! Clear space to receive the Druid's Eye.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                                    return;
                                }

                                DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_druids_eye");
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
                                        player.Out.SendMessage("Your inventory is full! The Druid's Eye has been dropped on the ground.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                                        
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
            if (args.Item.Id_nb == "quest_druids_eye")
            {
                Player.Out.SendMessage("You have claimed the Druid's Eye, still glimmering with ancient power.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnGiveItemToPlayer(args);
        }

        public override void OnLootItem(LootItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_druids_eye")
            {
                Player.Out.SendMessage("You have claimed the Druid's Eye, still glimmering with ancient power.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnLootItem(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Master Vismer" && target is GameNPC;
        }
    }

    public class Step_ReturnToVismer : BlackthornQuestStep
    {
        public Step_ReturnToVismer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Return to Master Vismer in Camelot with both components.";
            }
        }
        
        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Master Vismer")
            {
                var boneDust = wArgs.Inventory.GetFirstItemByID("quest_roman_skeleton_dust", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                var druidEye = wArgs.Inventory.GetFirstItemByID("quest_druids_eye", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                
                if (boneDust != null && druidEye != null)
                {
                    npc.SayTo(wArgs, $"Perfect! You have gathered both sacred relics, the bone dust of ancient discipline " +
                                     $"and the mystic eye that sees beyond the veil. These components shall serve " +
                                     $"our [dark purpose] well.");
                }
                else if (boneDust != null)
                {
                    npc.SayTo(wArgs, $"I see you carry the Roman bone dust, but where is the druid's eye? " +
                                     $"Both components are required for the rite of La Morti Parla.");
                }
                else if (druidEye != null)
                {
                    npc.SayTo(wArgs, $"You have the mystic eye, but I sense the Roman bone dust is missing. " +
                                     $"We need both relics to proceed with the binding ritual.");
                }
                else
                {
                    npc.SayTo(wArgs, $"You must gather both components before we can proceed - the bone dust " +
                                     $"from a Roman legionnaire and the eye from a druid.");
                }
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Master Vismer")
            {
                switch (args.Text)
                {
                    case "dark purpose":
                        var boneDust = wArgs.Inventory.GetFirstItemByID("quest_roman_skeleton_dust", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        var druidEye = wArgs.Inventory.GetFirstItemByID("quest_druids_eye", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

                        if (boneDust != null && druidEye != null)
                        {
                            npc.SayTo(wArgs, $"Indeed. These relics hold great power, but they require binding words to unite them. " +
                                             $"Travel to Cotswold and seek Master Ferowl. He possesses the ancient [incantations] " +
                                             $"needed to weave bone and eye into a focus of necromantic might.");
                        }
                        break;

                    case "incantations":
                        boneDust = wArgs.Inventory.GetFirstItemByID("quest_roman_skeleton_dust", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        druidEye = wArgs.Inventory.GetFirstItemByID("quest_druids_eye", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

                        if (boneDust != null && druidEye != null)
                        {
                            npc.SayTo(wArgs, $"Master Ferowl is a scholar of the old tongues. He will teach you the words " +
                                             $"that bind death to sight, discipline to wisdom. When you have learned from him, " +
                                             $"return and we shall complete the rite of La Morti Parla.");
                            this.Quest.AdvanceQuestStep();
                        }
                        else
                        {
                            npc.SayTo(wArgs, $"You must possess both sacred relics before I can guide you further. " +
                                             $"Gather the bone dust and the druid's eye first.");
                        }
                        break;
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Master Vismer" && target is GameNPC;
        }
    }

    public class Step_SpeakWithMasterFerowl : BlackthornQuestStep
    {
        public Step_SpeakWithMasterFerowl(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Travel to Cotswold and speak with Master Ferowl upstairs in the tavern.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Master Ferowl")
            {
                var boneDust = wArgs.Inventory.GetFirstItemByID("quest_roman_skeleton_dust", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                var druidEye = wArgs.Inventory.GetFirstItemByID("quest_druids_eye", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                
                if (boneDust != null && druidEye != null)
                {
                    npc.SayTo(wArgs, $"Ah, {wArgs.Name}. I sense dark energies about you, the echo of Roman discipline " +
                                 $"and the whisper of druidic sight. Master Vismer has sent you to me, right? " +
                                 $"You seek the [binding words] for La Morti Parla.");
                }
                else
                {
                    npc.SayTo(wArgs, $"Greetings, {wArgs.Name}. You carry yourself with purpose, but I sense you lack " +
                                 $"the components needed for the dark craft you seek. Return when you have " +
                                 $"both the bone dust and the mystic eye.");
                }
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Master Ferowl")
            {
                var boneDust = wArgs.Inventory.GetFirstItemByID("quest_roman_skeleton_dust", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                var druidEye = wArgs.Inventory.GetFirstItemByID("quest_druids_eye", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

                if (boneDust != null && druidEye != null)
                {
                    switch (args.Text)
                    {
                        case "binding words":
                            npc.SayTo(wArgs, $"The ancient tongues that unite disparate magics into one focused will. " +
                                             $"To bind bone to sight, death to wisdom, you must speak the [incantation] " +
                                             $"that bridges Roman discipline with druidic mystery.");
                            break;
                            
                        case "incantation":
                            npc.SayTo(wArgs, $"Listen well, for these words are old and their power is great. " +
                                             $"When Vismer weaves the ritual, the words are: " +
                                             $"'Mortis disciplina, oculus sapientiae, in umbra coniuncti sunt.' " +
                                             $"Remember them well - [the dead's discipline, the eye of wisdom, joined in shadow].");
                            break;
                            
                        case "the dead's discipline, the eye of wisdom, joined in shadow":
                            npc.SayTo(wArgs, $"Precisely. The Latin binds Roman order to mystical sight through shadow's embrace. " +
                                             $"You have learned what you came for. Return to Vismer, he waits to complete " +
                                             $"the rite of La Morti Parla. May the ancient powers serve you well.");
                            this.Quest.AdvanceQuestStep();
                            break;
                    }
                }
                else
                {
                    npc.SayTo(wArgs, $"The binding words require both components to be present. I will not speak " +
                                     $"the incantations until you carry both the bone dust and the druid's eye.");
                }
            }
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Master Ferowl" && target is GameNPC;
        }
    }
    public class Step_CompleteLaMortiParla : BlackthornQuestStep
    {
        public Step_CompleteLaMortiParla(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Return to Master Vismer in Camelot to complete the rite of La Morti Parla.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Master Vismer")
            {
                var boneDust = wArgs.Inventory.GetFirstItemByID("quest_roman_skeleton_dust", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                var druidEye = wArgs.Inventory.GetFirstItemByID("quest_druids_eye", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                
                if (boneDust != null && druidEye != null)
                {
                    npc.SayTo(wArgs, $"Welcome back, {wArgs.Name}. You have returned with both sacred relics and the binding words " +
                                     $"from Master Ferowl. The time has come to [weave the ritual] and complete La Morti Parla.");
                }
                else
                {
                    npc.SayTo(wArgs, $"You must possess both the Roman bone dust and the druid's eye before we can " +
                                     $"complete the rite. The ritual requires both components to succeed.");
                }
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Master Vismer")
            {
                var boneDust = wArgs.Inventory.GetFirstItemByID("quest_roman_skeleton_dust", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                var druidEye = wArgs.Inventory.GetFirstItemByID("quest_druids_eye", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

                
                    switch (args.Text)
                    {
                        case "weave the ritual":
                        if (boneDust != null && druidEye != null)
                        {
                            npc.SayTo(wArgs, $"Indeed. Place the relics before me and speak the binding words that Master Ferowl taught you. " +
                                             $"The incantation will unite Roman discipline with druidic sight through shadow's [embrace].");

                        }
                        break;   
                        case "embrace":
                        // Remove the quest items as they are consumed in the ritual
                        if (boneDust != null && druidEye != null)
                        {
                           
                            wArgs.Inventory.RemoveItem(boneDust);
                            wArgs.Out.SendMessage("The Roman Skeleton Dust dissolves into shadow as the ritual begins.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                                                     
                            wArgs.Inventory.RemoveItem(druidEye);
                            wArgs.Out.SendMessage("The Druid's Eye merges with the darkness, its ancient power released.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);

                            npc.SayTo(wArgs, $"~Vismer weaves arcane gestures as shadow and light dance around the relics~");
                            npc.SayTo(wArgs, $"Mortis disciplina, oculus sapientiae, in umbra coniuncti sunt!");
                            npc.SayTo(wArgs, $"The ritual is complete! The essence of La Morti Parla now flows through you. " +
                                             $"The dead shall speak when you command, and ancient wisdom shall guide your path. " +
                                             $"You have mastered another fragment of the Scura Tragedia's dark [design].");
                        }   
                            break;
                            
                        case "design":
                            // Only allow quest completion if items were already consumed in the ritual
                            var checkBoneDust = wArgs.Inventory.GetFirstItemByID("quest_roman_skeleton_dust", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                            var checkDruidEye = wArgs.Inventory.GetFirstItemByID("quest_druids_eye", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                            
                            if (checkBoneDust == null && checkDruidEye == null)
                            {
                                // Items were consumed, ritual was completed
                                npc.SayTo(wArgs, $"This is but one thread in the greater tapestry of shadow magic. Your journey into " +
                                                 $"the darker arts has only begun. Go now, and may the power of La Morti Parla serve you well."); 
                                this.Quest.AdvanceQuestStep();
                            }
                            else
                            {
                                // Items still present, ritual not completed
                                npc.SayTo(wArgs, $"The ritual must be completed first. Speak the words '[embrace]' to bind the relics.");
                            }
                            break;
                    }
            }
            else
            {
                npc.SayTo(wArgs, $"The ritual cannot proceed without both sacred components. Return when you have " +
                                    $"gathered the bone dust and the druid's eye.");
            }
        }
    }
}

