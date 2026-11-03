using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using System;
using System.Linq;

namespace Blackthorn.GS
{
    [QuestStep(typeof(Step_LearnEnhanceCommand), Order = 1)]
    [QuestStep(typeof(Step_EnhanceOwnItem), Order = 2)]
    [QuestStep(typeof(Step_StartQualityAssessment), Order = 3)]
    [QuestStep(typeof(Step_ReviewEnhancementRewards), Order = 4)]
    [QuestStep(typeof(Step_EnhanceForAnotherPlayer), Order = 5)]
    public class EnhancementTutorialQuest : BlackthornQuest
    {
        public const int ENHANCEMENT_TUTORIAL_QUEST_ID = 888891;
        private const int TutorialRewardCount = 5;

        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

public EnhancementTutorialQuest(GamePlayer questingPlayer, DbCharacterXRewardQuest charQuest, RewardQuestTemplate baseQuest)
            : base(questingPlayer, charQuest, baseQuest)
        {
        }

        public override string Story => "Your crafting master has a simple first lesson for you: use /enhance to open the enhancement window, enhance one of your own items with your main craft (always free), wear it into combat to start its stages, then come back for the next step.";

        public override string QuestLogDescription => "Use /enhance, enhance one of your own items, take it through its stages in combat, review the enhancement rules with your crafting master, then enhance an item for a nearby group member.";

        public override bool CanObjectStartQuest(GameObject obj)
        {
            return obj is CraftNPC;
        }

        public override bool CheckQuestQualification(GameObject giver, GamePlayer player)
        {
            if (!base.CheckQuestQualification(giver, player))
                return false;

            if (giver is not CraftNPC craftNpc || player is not BTPlayer btPlayer)
                return false;

            if (!SupportsEnhancementSkill(btPlayer.CraftingPrimarySkill))
                return false;

            return craftNpc.TheCraftingSkill == btPlayer.CraftingPrimarySkill;
        }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            if (!GoalsCompleted())
                return false;

            return MatchesCraftingMaster(npc, player);
        }

        public override bool FinishQuest(GameObject obj)
        {
            bool finished = base.FinishQuest(obj);
            if (!finished || QuestPlayer is not BTPlayer player)
                return finished;

            GiveTutorialSalvageReward(player);
            return true;
        }

        const string uuid = "EnhancementTutorialQuest";
        public static void InitializeEnhancementTutorialQuest()
        {
            try
            {
                var existingQuest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("UUID").IsEqualTo(uuid));
                if (existingQuest != null)
                {
                    if (GameObject.DataQuestCache.Any(q => q.DBDataQuest.UUID == uuid) == false)
                        GameObject.AddDataQuestToCache(existingQuest, typeof(EnhancementTutorialQuest));

                    return;
                }

                var dbQuest = new DBRewardQuest
                {
                    ID = ENHANCEMENT_TUTORIAL_QUEST_ID,
                    Name = "Craft Lesson: First Enhancement",
                    Category = "Introduction",
                    StartObject = "{}",
                    Summary = "Use /enhance, practice your first item enhancement, and learn how its bonuses unlock in stages in combat.",
                    StoryText = "Your crafting master has a simple first lesson for you: use /enhance to open the enhancement window, enhance one of your own items with your main craft (always free), wear it into combat to start its stages, then come back for the next step.",
                    AcceptText = "Start by using /enhance to open the enhancement window. Enhance one of your own items with your main craft - the window shows exactly what you will get before you commit - then fight a few green-or-harder enemies with it equipped and come back so I can walk you through the rest.",
                    MaxCount = 1,
                    MinLevel = 1,
                    MaxLevel = 50,
                    RewardMoney = 0,
                    RewardXP = 0,
                    RewardRP = 0,
                    FinishType = 1,
                    Type = 0,
                    StartTime = DateTime.UtcNow,
                    Creator = "EnhancementTutorialQuest",
                    UUID = uuid,
                    NumberOfOptionalRewards = 0,
                    ClassType = typeof(EnhancementTutorialQuest).FullName
                };

                GameServer.Database.AddObject(dbQuest);

                var dbStep = new DBRewardQuestStep
                {
                    QuestID = ENHANCEMENT_TUTORIAL_QUEST_ID,
                    Description = "Complete your first enhancement lesson",
                    StepType = 1,
                    RepeatNo = 1,
                    XOffset = 0,
                    YOffset = 0,
                    ZoneID = 0,
                };

                GameServer.Database.AddObject(dbStep);
                GameObject.AddDataQuestToCache(dbQuest, typeof(EnhancementTutorialQuest));
            }
            catch (Exception ex)
            {
                log.Error($"Failed to initialize EnhancementTutorialQuest: {ex.Message}", ex);
            }
        }

        internal static bool SupportsEnhancementSkill(eCraftingSkill skill)
        {
            return skill == eCraftingSkill.WeaponCrafting ||
                   skill == eCraftingSkill.ArmorCrafting ||
                   skill == eCraftingSkill.Fletching ||
                   skill == eCraftingSkill.Tailoring ||
                   skill == eCraftingSkill.SpellCrafting ||
                   skill == eCraftingSkill.Alchemy;
        }

        internal static bool MatchesCraftingMaster(GameObject target, GamePlayer player)
        {
            if (target is not CraftNPC craftNpc || player is not BTPlayer btPlayer)
                return false;

            return SupportsEnhancementSkill(btPlayer.CraftingPrimarySkill) && craftNpc.TheCraftingSkill == btPlayer.CraftingPrimarySkill;
        }

        internal static bool HasEquippedSelfEnhancedItem(BTPlayer player)
        {
            foreach (var item in player.Inventory.EquippedItems)
            {
                if (item?.ItemData == null)
                    continue;

                bool unfinishedPrimary = item.ItemData.BaseEnhancementType > 0 &&
                    !item.ItemData.QualityAssessmentCompleted &&
                    item.ItemData.AccountEnhancedBy == player.AccountName;

                bool unfinishedSecondary = QualityAssessmentService.HasSpecialEffectEnhancement(item.ItemData) &&
                    !item.ItemData.QualityAssessmentCompleted &&
                    item.ItemData.AccountAlchemyEnhancedBy == player.AccountName
                    || item.ItemData.AccountSpellcraftEnhancedBy == player.AccountName;

                if (unfinishedPrimary || unfinishedSecondary)
                    return true;
            }

            return false;
        }

        internal static bool IsEligibleQualityAssessmentKill(BTPlayer player, GameLiving target)
        {
            if (player == null || target == null)
                return false;

            if (target is GamePlayer)
                return true;

            return player.GetConLevel(target) >= -2;
        }

        internal static void SendRewardOverview(BTPlayer player)
        {
            string skillName = CraftingMgr.GetSkillFriendlyName(player.CraftingPrimarySkill);
            bool primaryEnhancement = player.CraftingPrimarySkill == eCraftingSkill.WeaponCrafting ||
                                      player.CraftingPrimarySkill == eCraftingSkill.ArmorCrafting ||
                                      player.CraftingPrimarySkill == eCraftingSkill.Fletching ||
								  player.CraftingPrimarySkill == eCraftingSkill.Tailoring ||
								  player.CraftingPrimarySkill == eCraftingSkill.SpellCrafting ||
								  player.CraftingPrimarySkill == eCraftingSkill.Alchemy;

            player.Out.SendMessage("You can only enhance with your main craft, and it is always free. The skill needed is the item's level x 20 - 300, and items level 49 or higher cannot be enhanced.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("An item can carry up to three enhancements, one of each: a base craft enhancement (from a crafter who specializes in the item's own craft), a Spellcrafting enhancement and an Alchemy enhancement, so a group with different crafters can all add to the same item. The result shown before you commit is exactly what you get.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            if (primaryEnhancement)
            {
                if (player.CraftingPrimarySkill == eCraftingSkill.SpellCrafting || player.CraftingPrimarySkill == eCraftingSkill.Alchemy)
                {
                    player.Out.SendMessage($"{skillName} adds its own enhancement: Spellcraft gives a buff while worn that nearby group members share, plus an adaptive stat that tops up whichever main stat or Constitution you most lack, never past the cap (both do nothing in RvR zones); Alchemy gives a combat proc. The first enhancement on an item starts its stages: wear it and defeat green-or-harder foes, and each of three stages unlocks a third of every bonus.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    player.Out.SendMessage($"{skillName} enhances items of its own type (not jewelry) for +3 item levels and +3% quality. The first enhancement on an item starts its stages: wear it and defeat green-or-harder foes, and each of three stages unlocks a third of every bonus.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
            }
            else
            {
                player.Out.SendMessage($"{skillName} cannot enhance items, so you will need a crafter whose main craft is Weaponcraft, Armorcraft, Fletching, Tailoring, Spellcraft or Alchemy. Enhanced items unlock their bonuses in three stages as the owner wears them and defeats green-or-harder foes.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            player.Out.SendMessage("Enhancements added later join the item's current stage instead of restarting it, and apply in full at once on an item that has finished all its stages. Enhancers, and the item's crafter, earn skill points at each stage. When the last stage completes, the owner, the crafter and the enhancers receive completion experience, the item is repaired, and uncolored weapons gain a gray finish.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("Recovered Darkness Falls items are enhanced with seals instead: five seals of their tier at a matching station inside Darkness Falls, after which the item levels up as you fight.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static void GiveTutorialSalvageReward(BTPlayer player)
        {
            string itemId = player.Realm switch
            {
                eRealm.Hibernia => "copper_metal_bars",
                _ => "bronze_metal_bars",
            };

            DbItemTemplate template = GameServer.Database.FindObjectByKey<DbItemTemplate>(itemId);
            if (template == null)
            {
                log.Error($"Enhancement tutorial reward template not found: {itemId}");
                return;
            }

            DbInventoryItem rewardItem = GameInventoryItem.Create(template);
            rewardItem.Count = TutorialRewardCount;

            if (!player.ReceiveItem(null, rewardItem))
            {
                player.CreateItemOnTheGround(rewardItem);
                player.Out.SendMessage($"Your backpack is full, {TutorialRewardCount} {template.Name} have been placed on the ground.", eChatType.CT_Important, eChatLoc.CL_PopupWindow);
                return;
            }

            player.Out.SendMessage($"Your crafting master gives you {TutorialRewardCount} {template.Name} to begin your enhancement work.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }
    }

    public class Step_LearnEnhanceCommand : BlackthornQuestStep
    {
        public Step_LearnEnhanceCommand(BTPlayer player, EnhancementTutorialQuest quest)
            : base(player, quest)
        {
            Target = 1;
        }

        public override string Description => "Use /enhance to open the enhancement window for one of your own items.";

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action != EPlayerAction.UseCommand || eventArgs is not ExecuteCommandEventArgs commandArgs)
                return;

            string commandName = commandArgs.CommandText?.Split(' ').FirstOrDefault();
            if (!string.Equals(commandName, "enhance", StringComparison.OrdinalIgnoreCase))
                return;

            Quest.AdvanceQuestStep();
        }
    }

    public class Step_EnhanceOwnItem : BlackthornQuestStep
    {
        public Step_EnhanceOwnItem(BTPlayer player, EnhancementTutorialQuest quest)
            : base(player, quest)
        {
            Target = 1;
        }

        public override string Description => $"Enhance one of your own items with {CraftingMgr.GetSkillFriendlyName(Player.CraftingPrimarySkill)} (always free), then equip it for the next step.";

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action != EPlayerAction.EnhanceItem || eventArgs is not EnhanceEventArgs enhanceArgs)
                return;

            if (enhanceArgs.Enhancer?.Name == Player.Name && enhanceArgs.IsSelfEnhancement)
                Quest.AdvanceQuestStep();
        }
    }

    public class Step_StartQualityAssessment : BlackthornQuestStep
    {
        public Step_StartQualityAssessment(BTPlayer player, EnhancementTutorialQuest quest)
            : base(player, quest)
        {
            Target = 3;
        }

        public override string Description
        {
            get
            {
                if (Current >= Target)
                    return "Return to your crafting master for the next lesson.";

                return $"Equip your enhanced item, kill {Current}/{Target} green-or-better enemies, then delve it to track its stages.";
            }
        }

        public override void OnKillMob(EnemyKilledEventArgs args)
        {
            TryAdvance(args?.Target);
        }

        public override void OnKillPlayer(EnemyKilledEventArgs args)
        {
            TryAdvance(args?.Target);
        }

        private void TryAdvance(GameLiving target)
        {
            if (!EnhancementTutorialQuest.HasEquippedSelfEnhancedItem(Player))
                return;

            if (!EnhancementTutorialQuest.IsEligibleQualityAssessmentKill(Player, target))
                return;

            Quest.AdvanceQuestStep();
        }
    }

    public class Step_ReviewEnhancementRewards : BlackthornQuestStep
    {
        public Step_ReviewEnhancementRewards(BTPlayer player, EnhancementTutorialQuest quest)
            : base(player, quest)
        {
            Target = 1;
        }

        public override string Description => "Return to your crafting master and review the enhancement and stage rules.";

        public override void OnInteractWithNPC(InteractWithEventArgs args)
        {
            if (!EnhancementTutorialQuest.MatchesCraftingMaster(args?.Target, args?.Source as GamePlayer))
                return;

            EnhancementTutorialQuest.SendRewardOverview(Player);
            Quest.AdvanceQuestStep();
        }

        public override bool ShowQuestInteractIcon(GameObject target, GamePlayer player)
        {
            return EnhancementTutorialQuest.MatchesCraftingMaster(target, player);
        }
    }

    public class Step_EnhanceForAnotherPlayer : BlackthornQuestStep
    {
        public Step_EnhanceForAnotherPlayer(BTPlayer player, EnhancementTutorialQuest quest)
            : base(player, quest)
        {
            Target = 1;
        }

        public override string Description => $"Enhance an item for a nearby group member with {CraftingMgr.GetSkillFriendlyName(Player.CraftingPrimarySkill)} to finish the lesson; they accept or decline the request on their screen.";

        public override void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (action != EPlayerAction.EnhanceItem || eventArgs is not EnhanceEventArgs enhanceArgs)
                return;

            if (enhanceArgs.Enhancer?.Name == Player.Name && !enhanceArgs.IsSelfEnhancement)
                Quest.AdvanceQuestStep();
        }
    }
}
