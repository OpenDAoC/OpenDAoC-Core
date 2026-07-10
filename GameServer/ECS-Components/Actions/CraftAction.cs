using DOL.Database;
using DOL.GS.GameEvents;
using DOL.GS.PacketHandler;
using DOL.Language;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Typesense;

namespace DOL.GS
{
    public class CraftAction
    {
        protected static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        public const string CRAFT_QUEUE_LENGTH_PROPERTY = "CraftQueueLength";
        public const string CRAFT_QUEUE_REMAINING_PROPERTY = "CraftQueueRemaining";
        public const string RECIPE_TO_CRAFT_PROPERTY = "RecipeToCraft";
        public const string CRAFT_QUEUE = "CraftQueue";
        public const string CRAFT_QUEUE_AUTO_RETRY = "CraftQueueAutoRetry";
        public const string CRAFT_QUEUE_DB_ITEMS = "CraftQueueDBItems";
        private const double CRAFT_XP_TAPER_START_FRACTION = 0.5;
        private const double CRAFT_XP_MINIMUM_TAPER_MULTIPLIER = 0.3;

        private GamePlayer _owner;
        private Recipe _recipe;
        private AbstractCraftingSkill _skill;
        private int _craftTime;
        private long _startTick;
        private bool _finishedCraft;

        private long EndTime => _startTick + _craftTime;

        public CraftAction(GamePlayer owner, int CraftingTime, Recipe recipe, AbstractCraftingSkill skill)
        {
            _owner = owner;
            _startTick = GameLoop.GameLoopTime;
            _craftTime = CraftingTime * 1000;
            _recipe = recipe;
            _skill = skill;
            owner.craftComponent.CraftState = true;
        }

        public void Tick()
        {
            if (_owner.IsCrowdControlled)
            {
                CleanupCraftAction();
                return;
            }

            if (_owner.CurrentSpellHandler?.Spell.Uninterruptible == false)
            {
                CleanupCraftAction();
                return;
            }

            if (_owner.IsMoving)
            {
                CleanupCraftAction();
                _owner.Out.SendMessage(LanguageMgr.GetTranslation(_owner.Client.Account.Language, "AbstractCraftingSkill.CraftItem.MoveAndInterrupt"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (GameServiceUtils.ShouldTick(EndTime))
                MakeItem();

            if (_finishedCraft)
                CleanupCraftAction();
        }

        public void CleanupCraftAction()
        {
            _owner.craftComponent.CraftAction = null;
            _owner.craftComponent.CraftState = false;
            _finishedCraft = false;
            _owner.Out.SendCloseTimerWindow();
            _owner.TempProperties.RemoveProperty(CRAFT_QUEUE_REMAINING_PROPERTY);
           // _owner.TempProperties.RemoveProperty(CRAFT_QUEUE);
        }

        public static void StopWork(GamePlayer player)
        {
            
            player.TempProperties.SetProperty(CRAFT_QUEUE, null);
            player.craftComponent?.StopCraft();
            player.Out.SendCloseTimerWindow();
        }

        public static bool IsCrafting(GamePlayer player)
        {
            IList<ushort> recipeQueue = player.TempProperties.GetProperty<IList<ushort>>(CRAFT_QUEUE, null);
            if (recipeQueue == null || recipeQueue.Count == 0)
            {
                return false;
            }
            return true;
        }

        protected virtual void MakeItem()
        {
            BTPlayer player = _owner as BTPlayer;
            Recipe recipe = _recipe;
            AbstractCraftingSkill skill = _skill;
            IList<ushort> recipeQueue = _owner.TempProperties.GetProperty<IList<ushort>>(CRAFT_QUEUE, null);
            int queue = _owner.TempProperties.GetProperty<int>(CRAFT_QUEUE_LENGTH_PROPERTY);
            int remainingToCraft = _owner.TempProperties.GetProperty<int>(CRAFT_QUEUE_REMAINING_PROPERTY);
            bool autoRetry = _owner.TempProperties.GetProperty<bool>(CRAFT_QUEUE_AUTO_RETRY, false);

            if (_owner == null || recipe == null || skill == null)
            {

                _owner?.Out.SendMessage("Could not find recipe or item to craft!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                log.Error("Crafting.MakeItem: Could not retrieve player, recipe, or raw materials to craft from CraftTimer.");
                return;
            }

            if (queue > 1 && remainingToCraft == 0)
                remainingToCraft = queue;

            _owner.Out.SendCloseTimerWindow();

            bool succeeded = Util.Chance(skill.CalculateChanceToMakeItem(_owner, recipe.Level));
            if (succeeded)
            {
                if (!skill.RemoveUsedMaterials(_owner, recipe))
                {
                    _owner.Out.SendMessage(LanguageMgr.GetTranslation(_owner.Client.Account.Language, "AbstractCraftingSkill.MakeItem.NotAllMaterials"), eChatType.CT_System, eChatLoc.CL_SystemWindow);

                    CleanupCraftAction();
                    return;
                    
                }

                _owner.TempProperties.SetProperty(CRAFT_QUEUE_REMAINING_PROPERTY, --remainingToCraft);
                skill.BuildCraftedItem(_owner, recipe);

                skill.GainCraftingSkillPoints(_owner, recipe);
                long xp = 0;
                if (player.CraftingPrimarySkill == recipe.RequiredCraftingSkill)
                {
                    xp = CraftingMgr.GetXPGainForRecipe(player, recipe, skill);
                }

                if (xp > 0)
                {
                    long currentLevelExp = player.ExperienceForNextLevel - player.ExperienceForCurrentLevel;
                    long maxCraftExpThisLevel = currentLevelExp / 2;
                    long craftExpThisLevel = Math.Max(0, player.Settings.CraftExpThisLevel);
                    long remainingCraftExpThisLevel = maxCraftExpThisLevel - craftExpThisLevel;

                    if (remainingCraftExpThisLevel <= 0)
                    {
                        xp = 0;
                        player.Out.SendMessage($"You have reached the maximum amount of experience you can gain from crafting for this level!", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
                    }
                    else
                    {
                        long taperStartsAt = (long)(maxCraftExpThisLevel * CRAFT_XP_TAPER_START_FRACTION);
                        if (craftExpThisLevel >= taperStartsAt)
                        {
                            long taperRange = Math.Max(1, maxCraftExpThisLevel - taperStartsAt);
                            double taperProgress = Math.Clamp((double)(craftExpThisLevel - taperStartsAt) / taperRange, 0, 1);
                            double taperMultiplier = 1 - ((1 - CRAFT_XP_MINIMUM_TAPER_MULTIPLIER) * taperProgress);
                            xp = Math.Max(1, (long)Math.Round(xp * taperMultiplier));
                        }

                        if (xp > remainingCraftExpThisLevel)
                        {
                            xp = remainingCraftExpThisLevel;
                            player.Out.SendMessage($"You have reached the maximum amount of experience you can gain from crafting for this level!", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
                        }
                    }
                }

                if (xp > 0)
                {
                    player.GainExperience(eXPSource.Crafting, xp);
                }
            }
            else
            {
                _owner.Out.SendMessage(LanguageMgr.GetTranslation(_owner.Client.Account.Language, "AbstractCraftingSkill.MakeItem.LoseNoMaterials", recipe.Product.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                _owner.Out.SendPlaySound(eSoundType.Craft, 0x02);
            }

            // Check if we're working from a queue
            if (recipeQueue != null && recipeQueue.Count > 0)
            {
                if (succeeded || autoRetry == false)
                {
                    // Remove the current recipe from the queue
                    recipeQueue.RemoveAt(0);
                }
                if (_owner is BTPlayer btp)
                {
                    List<string> idnbs = new List<string>();
                    var craftQueueDbItems = player.TempProperties.GetProperty<List<DbCraftedItem>>(CRAFT_QUEUE_DB_ITEMS);
                    foreach (var dd in DumpCraftingData.CraftedItemsCache)
                    { 
                    }
                    foreach (var id in recipeQueue)
                    {
                        var existing = craftQueueDbItems.FirstOrDefault(a => a.CraftedItemID == id.ToString());
                        if (existing != null)
                        {
                            idnbs.Add(existing.Id_nb);
                        }
                    }
                    btp.WebSocket.SendCraftQueue(idnbs);
                }
                // If there are more recipes in the queue, start the next one
                if (recipeQueue.Count > 0)
                {
                    _owner.CraftItemList(recipeQueue);
                    return;
                }
                else
                {
                    // Queue is empty, clean up
                    _owner.TempProperties.RemoveProperty(CRAFT_QUEUE);
                    _finishedCraft = true;
                }
            }
            else if (remainingToCraft > 0)
            {
                if (skill.CheckRawMaterials(_owner, recipe))
                {
                    _startTick = GameLoop.GameLoopTime;
                    _owner.Out.SendTimerWindow(LanguageMgr.GetTranslation(_owner.Client.Account.Language, "AbstractCraftingSkill.CraftItem.CurrentlyMaking", recipe.Product.Name), skill.GetCraftingTime(_owner, recipe));
                    _finishedCraft = false;
                    _owner.craftComponent.AddRecipe(recipe);
                }
                else
                    _finishedCraft = true;
            }
            else
            {
                _owner.TempProperties.RemoveProperty(CRAFT_QUEUE_REMAINING_PROPERTY);
                _finishedCraft = true;
            }
            if (BlackthornUtils.Debug)
            {
            }
            //player.WebSocket.SendUpdateInventory();
        }
    }
}
