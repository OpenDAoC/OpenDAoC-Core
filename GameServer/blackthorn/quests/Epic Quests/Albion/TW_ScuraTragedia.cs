using Discord;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.GS.PlayerClass;
using DOL.GS.Quests;
using DOL.GS.Quests.Hibernia;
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
    [QuestStep(typeof(Step_TalkToMasterVismer), Order = 1)]
    [QuestStep(typeof(Step_TalkToScribeEril), Order = 2)]
    [QuestStep(typeof(Step_TalkToScribeVeral), Order = 3)]
    [QuestStep(typeof(Step_TalkToBrotherDarren), Order = 4)]
    [QuestStep(typeof(Step_TalkToOlorustos), Order = 5)]
    [QuestStep(typeof(Step_SummonSpirit), Order = 6)]
    [QuestStep(typeof(Step_ReturnToMasterVismer), Order = 7)]
    public class Quest_TW_ScuraTragedia : BlackthornQuest
    {
        private static SummoningCircleArea summoningCircle = null;

        //Traveler's Way -- Scura Tragedia
        public Quest_TW_ScuraTragedia(DBRewardQuest dataQuest)
            : base(dataQuest)
        {

        }
        public Quest_TW_ScuraTragedia(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {

        }

        [ScriptLoadedEvent]
        public static void CreateSummoningCircle(DOLEvent e, object sender, EventArgs args)
        {
            // Create the summoning circle area
            summoningCircle = new SummoningCircleArea();
            summoningCircle.AddToWorld();
        }

        [ScriptUnloadedEvent]
        public static void RemoveSummoningCircle(DOLEvent e, object sender, EventArgs args)
        {
            // Clean up the summoning circle when script unloads
            if (summoningCircle != null)
            {
                summoningCircle.RemoveFromWorld();
                summoningCircle = null;
            }
        }

        public override string Story
        {
            get
            {
                return $"Master Vismer of Camelot entrusts you with his signet ring, sending you to the tower of Adribard's Retreat where Scribe Eril watches over the swamp. " +
                       $"From his words you trace the whispers of necromancers to Scribe Veral, west of Camelot's castle, and onward to Brother Darren in Vetusta Abbey. " +
                       $"The ring opens Darren's tongue, speaking of a spirit bound to a stone circle, and Olorustos of the Lethantis Association guides you to its resting place. " +
                       $"In the Salisbury Plains, you wait for night and call the spirit with 'proximare spiritus nonorare' in the stone circle next to a tower. " +
                       $"Her riddle yields to your answer 'life becomes death' and she grants the hidden names. " +
                       $"You return to Camelot, placing Vismer's ring in his hand, the weight of the journey still upon you.";
            }
        }

        public override string QuestLogDescription
        {
            get
            {
                return "Master Vismer has given you his signet ring to uncover the list of necromancers. Speak with Eril, Veral, Darren, and Olorustos, summon the spirit at Salisbury Plains, answer her riddle, and return the ring to him in Camelot.";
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

            bool hasCompletedWisdom = false;
            foreach (AbstractQuest q in player.GetFinishedQuests())
            {
                if (q.Name == "Wisdom (Epic 2)" || (q is DQRewardQ dq && dq.ID == 8004))
                {
                    hasCompletedWisdom = true;
                    return giver.Name == "Master Vismer" && giver is GameNPC;
                }
            }

            if (!hasCompletedWisdom)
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
            var item = m_questPlayer.Inventory.GetFirstItemByID("quest_gold_signet_ring", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (item != null)
            {
                m_questPlayer.Inventory.RemoveItem(item);
                m_questPlayer.Out.SendMessage($"The Gold Signet Ring has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                var scroll = m_questPlayer.Inventory.GetFirstItemByID("quest_scroll_of_summoning", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (scroll != null)
                {
                    m_questPlayer.Inventory.RemoveItem(scroll);
                    m_questPlayer.Out.SendMessage($"The Scroll of Summoning has been removed from your inventory.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                }
            }
        }

    }

    /// <summary>
    /// Custom NPCArea for the summoning circle in Salisbury Plains
    /// </summary>
    public class SummoningCircleArea : NPCArea
    {
        private const int SALISBURY_REGION = 239;

        public SummoningCircleArea()
        {
            this.Name = "Ancient Summoning Circle";
            this.GuildName = "Mystical Area";
            this.Model = 1; // Invisible model
            this.Size = 1;
            this.Level = 50;
            this.Realm = eRealm.None;
            
            // Set location from the coordinates in the story
            this.X = 561132;
            this.Y = 593095;
            this.Z = 2542; // Adjust based on terrain height
            this.Heading = 0;
            this.CurrentRegionID = SALISBURY_REGION;
        }

        public override bool AddToWorld()
        {
            bool added = base.AddToWorld();
            if (added)
            {
                // Set up the NPCAreaBrain with appropriate range
                if (Brain is NPCAreaBrain areaBrain)
                {
                    areaBrain.AggroRange = 400;
                }
                else
                {
                    NPCAreaBrain brain = new NPCAreaBrain();
                    brain.AggroRange = 400;
                    SetOwnBrain(brain);
                }
            }
            return added;
        }

        public override bool IsVisibleTo(GameObject checkObject)
        {
            // Only visible to GMs for debugging
            if (checkObject is GamePlayer player)
            {
                return player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM;
            }
            return false;
        }

        public override bool CanEnterArea(BTPlayer player)
        {
            var quest = player.IsDoingQuest(typeof(Quest_TW_ScuraTragedia)) as Quest_TW_ScuraTragedia;
            if (quest != null)
            {
                // Check if we're on the SummonSpirit step or beyond
                var summonStep = quest.Goals.FirstOrDefault(g => g is Step_SummonSpirit);
                if (summonStep != null && quest.CurrentGoal != null)
                {
                    return quest.CurrentGoal.GoalIndex >= summonStep.GoalIndex;
                }
            }
            return false;
        }

        public override void OnEnterArea(BTPlayer player)
        {
            base.OnEnterArea(player);
            player.Out.SendMessage("You feel ancient magical energies emanating from this sacred circle.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public override void OnLeaveArea(BTPlayer player)
        {
            base.OnLeaveArea(player);
            player.Out.SendMessage("The mystical energies fade as you leave the sacred circle.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }

    public class Step_TalkToMasterVismer : BlackthornQuestStep
    {
        public Step_TalkToMasterVismer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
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
                npc.SayTo(wArgs, $"Ah, my student. I have a task for you. You must take this [ring] and travel to Adribard's Retreat. Seek Scribe Eril, a vassal of Lord Adribard.");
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
                    case "ring":
                        var player = this.Player;
                        if (player == null)
                            return;

                        DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_gold_signet_ring");
                        if (itemTemplate != null)
                        {
                            GameInventoryItem item = GameInventoryItem.Create(itemTemplate);
                            if (player.ReceiveItem(npc, item))
                            {
                                npc.SayTo(wArgs, $"Take this Gold Signet Ring, my mark and my authority. With it, travel to Adribard's Retreat, where Scribe Eril serves as vassal to Lord Adribard.");
                                npc.SayTo(wArgs, $"You will find him atop the tower, gazing over the swamp. Show him the ring and speak to him of the undead. He alone knows where to begin the search for the lost knowledge of necromancy.");
                            }
                            else
                            {
                                npc.SayTo(wArgs, $"Your bags seem quite full, {wArgs.Name}. Make some space and I'll give you the ring.");
                            }
                        }
                        break;
                }
            }
        }

        public override void OnGiveItemToPlayer(ReceiveItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_gold_signet_ring")
            {
                Player.Out.SendMessage("You have received the Gold Signet Ring.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnGiveItemToPlayer(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Master Vismer" && target is GameNPC;
        }
    }

    public class Step_TalkToScribeEril : BlackthornQuestStep
    {
        public Step_TalkToScribeEril(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Travel to Adribard's Retreat and meet Scribe Eril atop the tower.";
            }
        }
        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Scribe Eril")
            {
                npc.SayTo(wArgs, $"Well met. I see you have the gold signet ring from Master Vismer. I guess you are here to know more about the [undead] and the list of wizards who have studied necromancy?");
            }
            if (npc.Name == "Master Vismer")
            {
                npc.SayTo(wArgs, $"You will find Scribe Eril atop the tower, gazing over the swamp. Show him the ring and speak to him of the undead. He alone knows where to begin the search for the lost knowledge of necromancy.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Scribe Eril")
            {
                switch (args.Text)
                {
                    case "undead":
                        npc.SayTo(wArgs, $"Ah… so you seek the names of those who walked the [dark path]. There is more to know than mere lists of wizards.");
                        break;
                    case "dark path":
                        npc.SayTo(wArgs, $"To continue, you must speak with [Scribe Veral] in Camelot. He knows who holds the secrets of the ritus a potential, the location and incantations that bind the spirits.");
                        break;
                    case "Scribe Veral":
                        npc.SayTo(wArgs, $"Travel west of the main castle in Camelot, and seek him there. Once he trusts your purpose, he will guide you to Brother Darren at Vetusta Abbey.");
                        this.Quest.AdvanceQuestStep();
                        break;

                }
            }
        }
        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Scribe Eril" && target is GameNPC;
        }
    }

    public class Step_TalkToScribeVeral : BlackthornQuestStep
    {
        public Step_TalkToScribeVeral(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Find Scribe Veral, west of the main castle in Camelot City.";
            }
        }
        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Scribe Veral")
            {
                npc.SayTo(wArgs, $"Greetings, young {Player.CharacterClass.Name}. I hear you have returned from Adribard's Retreat, bearing Vismer's gold signet ring. You seek knowledge of the [necromancers], do you not?");
            }
            if (npc.Name == "Scribe Eril")
            {
                npc.SayTo(wArgs, $"Travel west of the main castle in Camelot, and seek him there. Once Scribe Veral trusts your purpose, he will guide you to Brother Darren at Vetusta Abbey.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Scribe Veral")
            {
                switch (args.Text)
                {
                    case "necromancers":
                        npc.SayTo(wArgs, $"Indeed. But the true secrets are hidden, and only one knows the location and incantations of the ritus a potential. You must find [Brother Darren] at Vetusta Abbey.");
                        break; 
                    case "Brother Darren":
                        npc.SayTo(wArgs, $"He is wise, but cautious. Travel north out of Camelot and head west; the abbey is not far. Present the ring to him, it will show him you come with [authority] and purpose.");
                        break;
                    case "authority":
                        npc.SayTo(wArgs, $"Take care, traveler. The path ahead is filled with spirits that do not forgive the unprepared. Darren will guide you to the next step in your search.");
                        this.Quest.AdvanceQuestStep();
                        break;

                }
            }
        }
        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Scribe Veral" && target is GameNPC;
        }
    }

    public class Step_TalkToBrotherDarren : BlackthornQuestStep
    {
        public Step_TalkToBrotherDarren(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Leave Camelot's north gate, head west to the abbey, and present Vismer's ring.";
            }
        }
        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Brother Darren")
            {
                var item = wArgs.Inventory.GetFirstItemByID("quest_gold_signet_ring", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (item != null)
                {    
                    npc.SayTo(wArgs, $"Greetings, traveler. I see the [sigil] of Master Vismer upon you. That ring speaks more than words ever could.");
                }
                else
                {
                    npc.SayTo(wArgs, $"With this mark, you may ask what you will. You seek knowledge of [the spirits] and the stone circle, aren`t you?");
                }    
            }
            if (npc.Name == "Scribe Veral")
            {
                npc.SayTo(wArgs, $"Take care, traveler. The path ahead is filled with spirits that do not forgive the unprepared. Brother Darren at Vetusta Abbey will guide you to the next step in your search.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Brother Darren")
            {
                switch (args.Text)
                {
                    case "sigil":
                        var item = wArgs.Inventory.GetFirstItemByID("quest_gold_signet_ring", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        if (item != null)
                        {
                            wArgs.Inventory.RemoveItem(item);
                            wArgs.Out.SendMessage($"The Gold Signet Ring has been given to {npc.Name}.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        }
                        npc.SayTo(wArgs, $"With this mark, you may ask what you will. You seek knowledge of [the spirits] and the stone circle, aren`t you?");
                        break;
                    case "the spirits":
                        npc.SayTo(wArgs, $"I know that a spirit must be summoned, yet I do not know which circle holds it, nor the question it will ask. You must speak with [Olorustos] at the Lethantis Association, he has the guidance you need.");
                        break;
                    case "Olorustos":
                        npc.SayTo(wArgs, $"Olurustos will direct you to the summoning circle in Salisbury Plains. There, the spirits of the undead linger, and your answers await, if you are prepared.");
                        
                        DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_gold_signet_ring");
                        if (itemTemplate != null)
                        {
                            GameInventoryItem itemBack = GameInventoryItem.Create(itemTemplate);
                            if (wArgs.ReceiveItem(npc, itemBack))
                            {
                                // Quest advances via OnGiveItemToPlayer
                            }
                            else
                            {
                                wArgs.Out.SendMessage("Your inventory is full! Make space to receive the ring back.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                            }
                        }
                        break;

                }
            }
        }

        public override void OnGiveItemToPlayer(ReceiveItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_gold_signet_ring")
            {
                Player.Out.SendMessage("You have received the Gold Signet Ring.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnGiveItemToPlayer(args);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Brother Darren" && target is GameNPC;
        }
    }
    public class Step_TalkToOlorustos : BlackthornQuestStep
    {
        public Step_TalkToOlorustos(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Find Olorustos at the Lethantis Association.";
            }
        }
        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Olorustos")
            {
                npc.SayTo(wArgs, $"Greetings, {Player.CharacterClass.Name}. Brother Darren has spoken with you. You seek the [sigil] of the undead, do you not?");
            }
            if (npc.Name == "Brother Darren")
            {
                npc.SayTo(wArgs, $"Olurustos will direct you to the summoning circle in Salisbury Plains. There, the spirits of the undead linger, and your answers await, if you are prepared. You can find him in Lethantis Association.");
            }
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Olorustos")
            {
                switch (args.Text)
                {
                    case "sigil":
                        npc.SayTo(wArgs, $"I hear, you have spoken a lot. The ring has done its work, I see. You now [seek the path] to the stone circle in Salisbury Plains, where the spirits of the undead linger?");
                        break;
                    case "seek the path":
                        npc.SayTo(wArgs, $"In its mist, the undead whisper of necromancers long gone. A [summoning circle] lies within, where spirits can be called forth.");
                        break;
                    case "summoning circle":
                        npc.SayTo(wArgs, $"Go to Salisbury Plains, there is a stone circle south west, next to a tower. At night, speak the words \'proximare spiritus nonorare\' and then ask the spirit for her list. But beware, she will ask a riddle before revealing her knowledge.");
                        this.Quest.AdvanceQuestStep();
                        break;

                }
            }
        }
        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target.Name == "Olorustos" && target is GameNPC;
        }
    }

    public class Step_SummonSpirit : BlackthornQuestStep
    {
        private static readonly HashSet<string> HintWords = new HashSet<string> { "death", "life", "existence" };

        private bool spiritSummoned = false;
        private GameNPC summonedSpirit = null;
        private bool playerInSummoningArea = false;
        
        public Step_SummonSpirit(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Find the stone circle southwest of salisbury plains and say 'proximare spiritus nonorare'";
            }
        }

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action == EPlayerAction.EnterNPCArea && eventArgs is EnterNPCAreaEventArgs args)
            {
                // Check if it's the summoning circle
                if (args.Area.Name == "Ancient Summoning Circle")
                {
                    playerInSummoningArea = true;
                }
            }
            else if (action == EPlayerAction.LeaveNPCArea && eventArgs is LeaveNPCAreaEventArgs leaveArgs)
            {
                if (leaveArgs.Area.Name == "Ancient Summoning Circle")
                {
                    playerInSummoningArea = false;
                }
            }

            base.OnDoAction(action, eventArgs);
        }
        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name == "Spirit of the Lost Necromancer")
            {
                npc.SayTo(wArgs, "You have called me forth, mortal. I am bound to this circle, and I will answer your question, but first you must answer mine. Ask me for the [list] when you are ready.");
            }
            if (npc.Name == "Olorustos")
            {
                npc.SayTo(wArgs, $"Go to Salisbury Plains, there is a stone circle south west, next to a tower. At night, speak the words \'proximare spiritus nonorare\' and then ask the spirit for her list. But beware, she will ask a riddle before revealing her knowledge.");
            }
        }
        public override void OnSay(SayEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (!playerInSummoningArea)
            {
                wArgs.Out.SendMessage("You sense that this is not the right place for the summoning.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (args.Text.ToLower().Trim() == "proximare spiritus nonorare")
            {
                if (!IsNightTime(wArgs))
                {
                    wArgs.Out.SendMessage("The spirits do not answer during the day. Wait for nightfall.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }
                if (!spiritSummoned)
                {
                    SummonSpirit(wArgs);
                }
                else
                {
                    wArgs.Out.SendMessage("The spirit has already been summoned.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
            else if (summonedSpirit != null && args.Text.ToLower().Trim() == "list")
            {
                summonedSpirit.SayTo(wArgs, "You call upon me... the shadow of life passes us, as does the passage of time. When day turns to darkness, time fades into eternity. What then becomes of life?");
            }
            else if (summonedSpirit != null && HintWords.Contains(args.Text.ToLower().Trim()))
            {
                // Give hints for wrong but related answers
                summonedSpirit.SayTo(wArgs, "You speak of part of the truth, but not the whole. Think of the cycle... what does life transform into?");
            }
            else if (summonedSpirit != null && args.Text.ToLower().Trim() == "life becomes death")
            {
                                
                summonedSpirit.SayTo(wArgs, $"Your words echo within the ears of my brethren, {wArgs.CharacterClass.Name}! Remember what you have learned and do not speak unto others what you hear this day.");
                summonedSpirit.SayTo(wArgs, $"The necromancers who once walked these lands are Vislun, Bernor, Ignuixs, Ablivmu, Arnor, Blaise, Merlin, Ganieda, Viviane, Nimue, Morgana, Elaine, Garlon, Annowre and Byanne.");

                DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_scroll_of_summoning");
                if (itemTemplate != null)
                {
                    GameInventoryItem item = GameInventoryItem.Create(itemTemplate);
                    if (wArgs.ReceiveItem(summonedSpirit, item))
                    {
                        // wait 5 seconds before dismissing the spirit
                        new ECSGameTimer(summonedSpirit, new ECSGameTimer.ECSTimerCallback(DismissSpirit), 5000);
                        return;
                    }
                    else
                    { 
                        summonedSpirit.Say("You can not obtain the Scroll of Summoning, your inventory is full. Say the words again if you wish to receive it.");
                        wArgs.Out.SendMessage("Your inventory is full! You can not receive the Scroll of Summoning.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        new ECSGameTimer(summonedSpirit, new ECSGameTimer.ECSTimerCallback(DismissSpirit), 5000);
                        return;
                    }
                }

            }
            else if (summonedSpirit != null)
            {
                // wrong answer
                summonedSpirit.SayTo(wArgs, "That is not the answer I seek. Think carefully about the cycle of existence.");
            }

            base.OnSay(args);
        }

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            var wArgs = args.Source as BTPlayer;
            if (wArgs == null) return;

            if (args.Target is not GameNPC npc)
                return;

            if (npc.Name != "Spirit of the Lost Necromancer" || summonedSpirit == null)
                return;

            // Check if player is still in the summoning area
            if (!playerInSummoningArea)
            {
                wArgs.Out.SendMessage("The spirit's connection fades as you are too far from the sacred circle.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            switch (args.Text.ToLower().Trim())
            {
                case "list":
                    summonedSpirit.SayTo(wArgs, "You call upon me... the shadow of life passes us, as does the passage of time. When day turns to darkness, time fades into eternity. What then becomes of life?");
                    break;

                case "life becomes death":
                    summonedSpirit.SayTo(wArgs, $"Your words echo within the ears of my brethren, {wArgs.CharacterClass.Name}! Remember what you have learned and do not speak unto others what you hear this day.");
                    summonedSpirit.SayTo(wArgs, $"The necromancers who once walked these lands are Vislun, Bernor, Ignuixs, Ablivmu, Arnor, Blaise, Merlin, Ganieda, Viviane, Nimue, Morgana, Elaine, Garlon, Annowre and Byanne.");
                    
                    DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>("quest_scroll_of_summoning");
                    if (itemTemplate != null)
                    {
                        GameInventoryItem item = GameInventoryItem.Create(itemTemplate);
                        if(wArgs.ReceiveItem(summonedSpirit, item))
                        {
                            // wait 5 seconds before dismissing the spirit
                            new ECSGameTimer(summonedSpirit, new ECSGameTimer.ECSTimerCallback(DismissSpirit), 5000);
                            break;
                        }
                        else
                        {
                            summonedSpirit.SayTo(wArgs, "You can not obtain the Scroll of Summoning, your inventory is full. Say the words again if you wish to receive it.");
                            wArgs.Out.SendMessage("Your inventory is full! You can not receive the Scroll of Summoning.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                            new ECSGameTimer(summonedSpirit, new ECSGameTimer.ECSTimerCallback(DismissSpirit), 5000);
                            break;
                        }
                    }
                    break;

                case "death":
                case "life":
                case "existence":
                    // Give hints for wrong but related answers
                    summonedSpirit.SayTo(wArgs, "You speak of part of the truth, but not the whole. Think of the cycle... what does life transform into?");
                    break;

                default:
                    // wrong answer
                    summonedSpirit.SayTo(wArgs, "That is not the answer I seek. Think carefully about the cycle of existence.");
                    break;
            }

            base.OnWhisperWithNPC(args);
        }

        public override void OnGiveItemToPlayer(ReceiveItemEventArgs args)
        {
            if (args.Item.Id_nb == "quest_scroll_of_summoning")
            {
                Player.Out.SendMessage("You have received the Scroll of Summoning.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                this.Quest.AdvanceQuestStep();
            }
            base.OnGiveItemToPlayer(args);
        }

        private bool IsNightTime(BTPlayer player)
        {
            // Use the same night time logic as NightSpawn
            return player.CurrentRegion.IsNightTime;
        }

        private void SummonSpirit(BTPlayer player)
        {
            spiritSummoned = true;
            
            summonedSpirit = new GameNPC();
            summonedSpirit.Name = "Spirit of the Lost Necromancer";
            summonedSpirit.Model = 822; // Ghost model
            summonedSpirit.Size = 50;
            summonedSpirit.Level = 50;
            summonedSpirit.Realm = eRealm.None;
            summonedSpirit.Flags = GameNPC.eFlags.PEACE;
            summonedSpirit.CurrentRegionID = player.CurrentRegionID;
            
            // Position the spirit near the player
            summonedSpirit.X = player.X + Util.Random(-100, 100);
            summonedSpirit.Y = player.Y + Util.Random(-100, 100);
            summonedSpirit.Z = player.Z;
            summonedSpirit.Heading = (ushort)Util.Random(0, 4096); 
            summonedSpirit.AddToWorld();
            
            // Notify all nearby players
            foreach (GamePlayer nearbyPlayer in summonedSpirit.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                nearbyPlayer.Out.SendMessage("A spectral figure materializes from the ancient stones!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            }           
        }

        private int DismissSpirit(ECSGameTimer timer)
        {
            if (summonedSpirit != null)
            {
                summonedSpirit.SayTo(null, "My time in this realm ends. Farewell, mortal.");
                summonedSpirit.RemoveFromWorld();
                summonedSpirit = null;

                // Reset for potential re-summoning
                spiritSummoned = false; 
            }
            return 0;
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return target is GameNPC npc && npc.Name == "Spirit of the Lost Necromancer";
        }
    }

    public class Step_ReturnToMasterVismer : BlackthornQuestStep
    {
        public Step_ReturnToMasterVismer(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Return to the Academy in Camelot and speak with Master Vismer.";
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
                npc.SayTo(wArgs, $"Ah, you return… and I see you [carry] the spoils of your journey. Give me the ring and the Scroll of Summoning, that all may be secured.");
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
                    case "carry":
                        var ringItem = wArgs.Inventory.GetFirstItemByID("quest_gold_signet_ring", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        var scrollItem = wArgs.Inventory.GetFirstItemByID("quest_scroll_of_summoning", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        
                        if (ringItem != null && scrollItem != null)
                        {
                            wArgs.Inventory.RemoveItem(ringItem);
                            wArgs.Out.SendMessage($"The Gold Signet Ring has been given to {npc.Name}.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                            wArgs.Inventory.RemoveItem(scrollItem);
                            wArgs.Out.SendMessage($"The Scroll of Summoning has been given to {npc.Name}.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                            npc.SayTo(wArgs, $"Good. Your trustworthiness is [proven]. Few would deliver this safely after dealing with spirits and necromancers alike.");
                        }
                        else
                        {
                            npc.SayTo(wArgs, $"You speak of carrying spoils, but I need both the ring and the scroll. Return when you have both items.");
                        }
                        break;
                    case "proven":
                        // Verify items have been given before quest completion
                        ringItem = wArgs.Inventory.GetFirstItemByID("quest_gold_signet_ring", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                        scrollItem = wArgs.Inventory.GetFirstItemByID("quest_scroll_of_summoning", eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

                        // Items should be gone after "carry"
                        if (ringItem == null && scrollItem == null) 
                        {
                            npc.SayTo(wArgs, $"Excellent. With this, the knowledge of the dead is contained once more. You have done well, young {Player.CharacterClass.Name}. Take pride in your learning and your courage.");
                            this.Quest.AdvanceQuestStep();
                        }
                        else
                        {
                            npc.SayTo(wArgs, $"I still need both the ring and scroll before we can conclude this matter.");
                        }
                        break;

                }
            }
        }
    }
}
