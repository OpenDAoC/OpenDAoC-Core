using System;
using System.Linq;
using Blackthorn.GS;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Scripts;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_LearnAboutThidranki), Order = 1)]
    [QuestStep(typeof(Step_VisitBorderKeepMerchant), Order = 2)]
    [QuestStep(typeof(Step_BuyBattlegroundNecklace), Order = 3)]
    [QuestStep(typeof(Step_TravelToThidranki), Order = 4)]
    [QuestStep(typeof(Step_LearnAboutThidrankiBolster), Order = 5)]
    [QuestStep(typeof(Step_ConfirmThidrankiLesson), Order = 6)]
    public class IntroductionToThidrankiQuest : BlackthornQuest
    {
        public const int INTRODUCTION_TO_THIDRANKI_QUEST_ID = 888893;
        public const string QuestUuid = "IntroductionToThidrankiQuest";

        private const string BattlegroundNecklaceId = "battlegrounds_necklace";
        private const long OneGoldReward = 10000;

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public IntroductionToThidrankiQuest(DBRewardQuest dataQuest)
            : base(dataQuest)
        {
        }

        public IntroductionToThidrankiQuest(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, BlackthornQuest baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {
        }

        public override string Story =>
            "A Healer has offered to guide you through your first trip to Thidranki. Learn what the battleground is for, visit a border keep, buy the right necklace, wait on the portal pad, then hear how bolster helps you fight once you arrive.";

        public override string QuestLogDescription =>
            "Speak with a Healer about Thidranki, go to a border keep, buy a Battlegrounds Necklace, equip it in your Mythical slot, sit on the portal pad and wait for port, then speak with a Healer in Thidranki about bolster and finish there.";

        public override long RewardMoney => OneGoldReward;

        public override long RewardXP => RestedExperienceTutorialQuest.CalculateOneBubbleReward(QuestPlayer);

        public override bool CanObjectStartQuest(GameObject obj)
        {
            return obj is GameHealer;
        }

        public override bool CheckQuestQualification(GameObject giver, GamePlayer player)
        {
            if (!base.CheckQuestQualification(giver, player))
                return false;

            if (giver is not GameHealer)
                return false;

            DbBattleground battleground = GetThidrankiBattleground();
            if (battleground == null)
                return false;

            if (player.Level < battleground.MinLevel || player.Level > battleground.MaxLevel)
                return false;

            return battleground.MaxRealmLevel <= 0 || player.RealmLevel <= battleground.MaxRealmLevel;
        }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            return GoalsCompleted() && npc is GameHealer && IsInThidranki(player);
        }

        internal static bool IsHealer(GameObject target)
        {
            return target is GameHealer;
        }

        internal static bool IsMedallionMerchant(GameObject target)
        {
            return target is OFMerchant || target is OFMerchantHome;
        }

        internal static bool IsBattlegroundNecklace(DbInventoryItem item)
        {
            return item != null && string.Equals(item.Id_nb, BattlegroundNecklaceId, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsAtBorderKeep(GamePlayer player)
        {
            if (player == null)
                return false;

            return player.CurrentAreas.OfType<AbstractArea>().Any(area => area.Description is
                "Castle Sauvage" or
                "Snowdonia Fortress" or
                "Svasud Faste" or
                "Vindsaul Faste" or
                "Druim Ligen" or
                "Druim Cain");
        }

        internal static bool IsInThidranki(GamePlayer player)
        {
            return player?.CurrentRegionID == 238 || player?.CurrentZone?.ID == 299;
        }

        internal static DbBattleground GetThidrankiBattleground()
        {
            return GameServer.KeepManager?.GetBattleground(299);
        }

        internal static void SendThidrankiIntroduction(GamePlayer player, GameNPC healer)
        {
            if (player == null || healer == null)
                return;

            DbBattleground battleground = GetThidrankiBattleground();
            string eligibilityText = battleground == null
                ? "If you qualify for entry, travel to a border keep and speak with the Medallion Merchant there."
                : $"Thidranki is open to adventurers level {battleground.MinLevel} to {battleground.MaxLevel}, up to realm rank {battleground.MaxRealmLevel}.\n" +
                  "When you are eligible, travel to a border keep and speak with the Medallion Merchant there.";

            healer.SayTo(player,
                "Thidranki is a realm battleground meant to introduce you to organized RvR, scouting, and keep fighting without throwing you straight into the largest wars.\n" +
                eligibilityText + "\n" +
                "Buy a Battlegrounds Necklace, wear it in your Mythical slot, then sit on the portal pad and wait for the teleport.");
        }

        internal static void SendMerchantGuidance(GamePlayer player, GameNPC merchant)
        {
            if (player == null || merchant == null)
                return;

            merchant.SayTo(player,
                "The Battlegrounds Necklace will carry you to Thidranki.\n" +
                "Buy one, place it in your Mythical slot, then sit on the portal pad and wait for the teleport pulse.");
        }

        internal static void SendBolsterExplanation(GamePlayer player, GameNPC healer)
        {
            if (player == null || healer == null)
                return;

            healer.SayTo(player,
                "Inside Thidranki, bolster helps lower-level fighters compete by temporarily scaling them up toward the battleground's intended power.\n" +
                "At a high level, it fills in some missing stats, resists, and spec strength so you are closer to the bracket you are fighting in.\n" +
                "It is support, not perfection: your real level, training, equipment, and decisions still matter.\n" +
                "When you leave Thidranki, the bolster fades. If you understand, whisper \"I understand\" to me and I will finish your lesson.");
        }

        public static void InitializeIntroductionToThidrankiQuest()
        {
            try
            {
                var existingQuest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(QuestUuid));
                if (existingQuest != null)
                {
                    if (GameObject.DataQuestCache.Any(q => q.DBDataQuest.UUID == QuestUuid) == false)
                        GameObject.AddDataQuestToCache(new IntroductionToThidrankiQuest(existingQuest));

                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = INTRODUCTION_TO_THIDRANKI_QUEST_ID,
                    Name = "Introduction to Thidranki",
                    Category = "Introduction",
                    StartObject = "{}",
                    Summary = "Learn what Thidranki is, buy a Battlegrounds Necklace at a border keep, travel there, and hear how bolster works.",
                    StoryText = "A Healer has offered to guide you through your first trip to Thidranki. Learn what the battleground is for, visit a border keep, buy the right necklace, wait on the portal pad, then hear how bolster helps you fight once you arrive.",
                    AcceptText = "Speak with me about Thidranki, head to a border keep, buy a Battlegrounds Necklace from the Medallion Merchant, ride the pad to Thidranki, then return to a Healer there for the final lesson.",
                    FinishText = "You have completed your first lesson in Thidranki. May your realm profit from what you have learned.",
                    MaxCount = 1,
                    MinLevel = 1,
                    MaxLevel = 50,
                    RewardMoney = 0,
                    RewardXP = 0,
                    RewardRP = 0,
                    FinishType = 1,
                    Type = 0,
                    StartTime = DateTime.UtcNow,
                    Creator = nameof(IntroductionToThidrankiQuest),
                    UUID = QuestUuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(IntroductionToThidrankiQuest).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = INTRODUCTION_TO_THIDRANKI_QUEST_ID,
                    Description = "Complete your first Thidranki lesson",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(new IntroductionToThidrankiQuest(dbQuest));
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize IntroductionToThidrankiQuest: {ex.Message}", ex);
            }
        }
    }

    public class Step_LearnAboutThidranki : BlackthornQuestStep
    {
        public Step_LearnAboutThidranki(BTPlayer player, IntroductionToThidrankiQuest quest)
            : base(player, quest)
        {
            Target = 1;
        }

        public override string Description => "Speak with a Healer about Thidranki.";

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            if (!IntroductionToThidrankiQuest.IsHealer(args?.Target))
                return;

            if (args.Target is GameNPC healer)
                IntroductionToThidrankiQuest.SendThidrankiIntroduction(Player, healer);

            if (Current < Target)
                Quest.AdvanceQuestStep(args.Target);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return IntroductionToThidrankiQuest.IsHealer(target);
        }
    }

    public class Step_VisitBorderKeepMerchant : BlackthornQuestStep
    {
        public Step_VisitBorderKeepMerchant(BTPlayer player, IntroductionToThidrankiQuest quest)
            : base(player, quest)
        {
            Target = 1;
        }

        public override string Description => "Visit a border keep and speak with the Medallion Merchant.";

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            if (!IntroductionToThidrankiQuest.IsAtBorderKeep(Player))
                return;

            if (!IntroductionToThidrankiQuest.IsMedallionMerchant(args?.Target))
                return;

            if (args.Target is GameNPC merchant)
                IntroductionToThidrankiQuest.SendMerchantGuidance(Player, merchant);

            if (Current < Target)
                Quest.AdvanceQuestStep(args.Target);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return IntroductionToThidrankiQuest.IsAtBorderKeep(player) && IntroductionToThidrankiQuest.IsMedallionMerchant(target);
        }
    }

    public class Step_BuyBattlegroundNecklace : BlackthornQuestStep
    {
        public Step_BuyBattlegroundNecklace(BTPlayer player, IntroductionToThidrankiQuest quest)
            : base(player, quest)
        {
            Target = 1;
        }

        public override string Description => "Buy a Battlegrounds Necklace.";

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action != EPlayerAction.BuyItemFromMerchant || eventArgs is not BuyItemFromMerchantEventArgs buyArgs)
                return;

            if (!IntroductionToThidrankiQuest.IsAtBorderKeep(Player))
                return;

            if (!IntroductionToThidrankiQuest.IsBattlegroundNecklace(buyArgs.Item))
                return;

            Quest.AdvanceQuestStep();
        }
    }

    public class Step_TravelToThidranki : BlackthornQuestStep
    {
        public Step_TravelToThidranki(BTPlayer player, IntroductionToThidrankiQuest quest)
            : base(player, quest)
        {
            Target = 1;
        }

        public override string Description => "Wear the necklace, sit on the pad, and travel to Thidranki.";

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action != EPlayerAction.ChangeZone && action != EPlayerAction.ChangeRegion)
                return;

            if (!IntroductionToThidrankiQuest.IsInThidranki(Player))
                return;

            if (Current < Target)
                Quest.AdvanceQuestStep();
        }
    }

    public class Step_LearnAboutThidrankiBolster : BlackthornQuestStep
    {
        public Step_LearnAboutThidrankiBolster(BTPlayer player, IntroductionToThidrankiQuest quest)
            : base(player, quest)
        {
            Target = 1;
        }

        public override string Description => "Speak with a Healer in Thidranki about bolster.";

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            if (!IntroductionToThidrankiQuest.IsInThidranki(Player))
                return;

            if (!IntroductionToThidrankiQuest.IsHealer(args?.Target))
                return;

            if (args.Target is GameNPC healer)
                IntroductionToThidrankiQuest.SendBolsterExplanation(Player, healer);

            if (Current < Target)
                Quest.AdvanceQuestStep(args.Target);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return IntroductionToThidrankiQuest.IsInThidranki(player) && IntroductionToThidrankiQuest.IsHealer(target);
        }
    }

    public class Step_ConfirmThidrankiLesson : BlackthornQuestStep
    {
        private const string CompletionWhisper = "i understand";

        public Step_ConfirmThidrankiLesson(BTPlayer player, IntroductionToThidrankiQuest quest)
            : base(player, quest)
        {
            Target = 1;
        }

        public override string Description => "Whisper \"I understand\" to a Healer in Thidranki.";

        public override void OnWhisperWithNPC(WhisperEventArgs args)
        {
            if (!IntroductionToThidrankiQuest.IsInThidranki(Player))
                return;

            if (!IntroductionToThidrankiQuest.IsHealer(args?.Target))
                return;

            if (!string.Equals(args.Text?.Trim(), CompletionWhisper, StringComparison.OrdinalIgnoreCase))
                return;

            if (Current < Target)
                Quest.AdvanceQuestStep(args.Target);

            if (Quest.GoalsCompleted())
                Quest.FinishQuest(args.Target);
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return IntroductionToThidrankiQuest.IsInThidranki(player) && IntroductionToThidrankiQuest.IsHealer(target);
        }
    }
}
