using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.Quests;
using DOL.GS.Trainer;
using log4net;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_TalkToClassTrainer), Order = 1)]
    [QuestStep(typeof(Step_TalkToSirAmren), Order = 2)]
    [QuestStep(typeof(Step_TalkToLadyNimue), Order = 3)]
    [QuestStep(typeof(Step_TalkToCaptainRyder), Order = 4)]
    [QuestStep(typeof(Step_LocateStone), Order = 5)]
    [QuestStep(typeof(Step_ReturnToSirAmren), Order = 6)]
    public class Quest_StonesOfPower : BlackthornQuest
    {
        //Load from database (on initial server load, player doesnt exist)
        public Quest_StonesOfPower(DBRewardQuest dataQuest)
            : base(dataQuest)
        {
            
        }
        public Quest_StonesOfPower(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {

        }
        public override string Story 
        {
            get
            {
                return $"Sir Amren has received a message from Lady Nimue, the mysterious Lady of the Lake. She has requested an audience with someone from the guild and specifically asked for you. " +
                    $"Strange magical disturbances have been reported near Humberton, and the energies of the land may be under threat from dark forces. " +
                    $"Investigate the area, follow Nimue’s guidance, and uncover the truth behind the corrupted stones of power.";

            }
        }
        public override string QuestLogDescription
        {
            get
            {
                return "Lady Nimue, the mysterious Lady of the Lake, has requested your presence. Strange magical disturbances near Humberton hint at dark forces corrupting the land’s stones of power, investigate and uncover the truth.";
            }
        }
        public override bool CanObjectStartQuest(GameObject obj)
        {
            return obj is ArmsmanTrainer && obj is GameNPC && obj.CurrentRegionID == 10;
        }
        public override bool CanFinishQuestAtNPC(GameNPC npc)
        {
            if (!this.GoalsCompleted()) return false;

            return npc.Name == "Sir Amren" && npc is GameNPC;
        }
    }
    public class Step_TalkToClassTrainer : BlackthornQuestStep
    {
        public Step_TalkToClassTrainer(BTPlayer player, Quest_StonesOfPower quest) : base(player, quest)
        {
            Target = 1;
        }
        
        public override string Description
        {
            get
            {
                return $"Speak with your class trainer.";
            }
        }
        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            if (args.Target is ArmsmanTrainer && args.Target is GameNPC npc)
            {
                npc.SayTo(args.Source as BTPlayer, "The winds shift, and fate stirs, Lady Nimue has issued a [summons]. Speak with Sir Amren in Camelot. He awaits you on the landing.");
            }
        }
        public override void OnWhisperWithNPC(WhisperReceiveEventArgs args)
        {
            var wArgs = (WhisperReceiveEventArgs)args;
            if (wArgs.Text == "summons")
            {
                this.Quest.AdvanceQuestStep();
            }
        }
        public override bool ShowQuestInteractIcon(GameObject target)
        {
            return target is ArmsmanTrainer;
        }
    }

    public class Step_TalkToSirAmren : BlackthornQuestStep
    {
        public Step_TalkToSirAmren(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Speak with Sir Amren, who is upstairs on the landing in the Defenders of Albion building in the City of Camelot.";
            }
        }
       
        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            if (args.Target.Name == "Sir Amren" && args.Target is GameNPC npc)
            {
                npc.SayTo(args.Source as BTPlayer, $"Well met young Highlander. It is most fortunate that you are here. I just received a message that The Lady of the Lake, Nimue, has [requested an audience] with a representative of our guild.");
            }
        }
        public override void OnWhisperWithNPC(WhisperReceiveEventArgs args)
        {
            var wArgs = (WhisperReceiveEventArgs)args;
            if (wArgs.Target is GameNPC npc)
            {
                switch (wArgs.Text)
                {
                    case "requested an audience":
                        npc.SayTo(wArgs.Source as BTPlayer, "Sir Amren says, \"It must be providence that you have come. Your timing couldn't be more perfect. King Constantine needs our help, and after reviewing the work you've done for us in the past, I feel that you might be the [right person] for the task.\"");
                        break;
                    case "right person":
                        npc.SayTo(wArgs.Source as BTPlayer, "I would go myself but I have much to do here. Although you are new to our order, I think you are more than up to the task. You can find her far away in the frontier. No, that's not right. I think perhaps the [marshes] beyond the Campacorentin Forest are where you should look.");
                        break;
                    case "marshes":
                        npc.SayTo(wArgs.Source as BTPlayer, "Oh no, that would never do for one so inexperienced. Some say that she has been seen at a [small lake] just north of Nob's stable which is just outside of Cotswold village.");
                        break;
                    case "small lake":
                        npc.SayTo(wArgs.Source as BTPlayer, "There are some who believe that Nimue is the keeper of Excalibur, the [sword] of our lost king.");
                        break;
                    case "sword":
                        npc.SayTo(wArgs.Source as BTPlayer, "That is enough of my rambling. I don't think this has anything to do with magic swords or heroes of old. You had best be on your way now.");
                        this.Quest.AdvanceQuestStep();
                        break;
                }
            }
        }
    }

    public class Step_TalkToLadyNimue : BlackthornQuestStep
    {
        public Step_TalkToLadyNimue(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Speak with Lady Nimue at the small lake north of Nob's Stable in Camelot Hills.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            if (args.Target.Name == "Lady Nimue" && args.Target is GameNPC npc)
            {
                npc.SayTo(args.Source as BTPlayer, $"Greetings {args.Source.Name}, I thank you for answering [my call].");
            }
        }
        public override void OnWhisperWithNPC(WhisperReceiveEventArgs args)
        {
            var wArgs = (WhisperReceiveEventArgs)args;
            if (wArgs.Target is GameNPC npc)
            {
                switch (wArgs.Text)
                {
                    case "my call":
                        npc.SayTo(wArgs.Source as BTPlayer, "You should know that magic is everywhere. I have spent a great deal of time learning of all that surrounds us. The people, the beasts, the stars and even the [land] itself hold great power.\"");
                        break;
                    case "land":
                        npc.SayTo(wArgs.Source as BTPlayer, "I have learned much on my own and through the teachings of great minds. I understand that such forces are not to be used recklessly. There are others however, who are more concerned with power at the cost of [understanding].");
                        break;
                    case "understanding":
                        npc.SayTo(wArgs.Source as BTPlayer, "These are the truly dangerous ones. The forces at work in our world can be used for great things but the same magic could also bring [destruction] upon the realm.");
                        break;
                    case "destruction":
                        npc.SayTo(wArgs.Source as BTPlayer, "There are places where the energies of the land are strongest. There are such regions of power throughout the entire realm. Some of these places are clearly marked, like Stonehenge, while others are much more [difficult] to find.");
                        break;
                    case "difficult":
                        npc.SayTo(wArgs.Source as BTPlayer, "One such place is not far from Humberton Castle. I sense that someone is trying to corrupt the energy from that location. Make your way to [Humberton] and learn what you may of this disturbance.");      
                        break;
                    case "Humberton":
                        npc.SayTo(wArgs.Source as BTPlayer, "These strangers will attempt to hide in shadow and darkness but the place they seek will be marked by a stone of some kind. Captain Ryder knows well the woods surrounding the castle. Seek him out and he may aid you on your path.");
                        this.Quest.AdvanceQuestStep();
                        break;
                }
            }
        }
    }

    public class Step_TalkToCaptainRyder : BlackthornQuestStep
    {
        public Step_TalkToCaptainRyder(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Travel to Humberton and ask Captain Ryder about the stones of [power] that Nimue mentioned.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            if (args.Target.Name == "Captain Ryder" && args.Target is GameNPC npc)
            {
                npc.SayTo(args.Source as BTPlayer, $"Hello {args.Source.Name}, I have nothing to offer you. Are you here to tell me something?");
            }
        }
        public override void OnWhisperWithNPC(WhisperReceiveEventArgs args)
        {
            var wArgs = (WhisperReceiveEventArgs)args;
            if (wArgs.Target is GameNPC npc)
            {
                switch (wArgs.Text)
                {
                    case "power":
                        npc.SayTo(wArgs.Source as BTPlayer, "Did you say stones of power? I do not know of any [rings of stone] or great obelisks near the keep.\"");
                        break;
                    case "rings of stone":
                        npc.SayTo(wArgs.Source as BTPlayer, "I have seen two smaller stones on the hills to the south but we have increased our patrol to that side of town lately for other reasons. If there were any strange rituals going on we would have noticed. There is also a large rock to the north of the village before you get to the farmland. This could be the marker you seek.");
                        this.Quest.AdvanceQuestStep();
                        break;
                }
            }
        }
    }

    public class Step_LocateStone : BlackthornQuestStep
    {
        public Step_LocateStone(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Locate the stone north of Humberton, before the farm. Be prepared to fight any enemies you may encounter.";
            }
        }
        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            if (args.Target.Name == "druid seeker")
            {
                args?.Target.Say("You can not deny us. We have found many places of great power!");
                args?.Target.Say("I am but a candle in the sunlight. You have stopped nothing this day!");
                this.Quest.AdvanceQuestStep();
            }
        }
    }

    public class Step_ReturnToSirAmren : BlackthornQuestStep
    {
        public Step_ReturnToSirAmren(BTPlayer player, BlackthornQuest quest) : base(player, quest)
        {
            Target = 1;
        }

        public override string Description
        {
            get
            {
                return $"Return to Sir Amren in Camelot. Tell him what you have learned of the stones.";
            }
        }

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            string title = "Armsman";
            if (args.Source.Gender == eGender.Female)
                title = "Armswoman";

            if (args.Target.Name == "Sir Amren" && args.Target is GameNPC npc)
            {
                npc.SayTo(args.Source as BTPlayer, $"It seems the Lady was right. You do show great promise as a {title}. Tell me now, what have you learned about these strange druids and their [dealings] in Humberton?");
            }
        }
        public override void OnWhisperWithNPC(WhisperReceiveEventArgs args)
        {
            var wArgs = (WhisperReceiveEventArgs)args;
            if (wArgs.Target is GameNPC npc)
            {
                switch (wArgs.Text)
                {
                    case "dealings":
                        npc.SayTo(wArgs.Source as BTPlayer, "I don't understand much about the energies from the ground. I will [pass] what you have learned onto the Lady. I have a few scouts who keep in contact with her.\"");
                        break;
                    case "pass":
                        npc.SayTo(wArgs.Source as BTPlayer, "Don't look surprised. You were not a simple errand boy sent to fetch orders. She asked to see you by name and so you were sent. Some say that she can see glimpses of the future. If she thinks you are [important] then I will not be the one to tell her otherwise.");
                        break;
                    case "important":
                        npc.SayTo(wArgs.Source as BTPlayer, "Don't get carried away. She won't be handing you a sword any time soon. I do think your [service] calls for some reward though.");
                        break;
                    case "service":
                        npc.SayTo(wArgs.Source as BTPlayer, "Take this for now. Keep in contact as you grow into your abilities. I am sure we will need your help again.");
                        this.Quest.AdvanceQuestStep();
                        break;
                }
            }
        }
    }
}
