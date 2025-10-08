using DOL.Database;
using DOL.Events;
using DOL.GS.Effects;
using DOL.GS.PacketHandler;
using DOL.Language;
using System;

namespace DOL.GS.Spells
{
    /// <summary>
    /// Simple spell handler for using items that should work in any zone
    /// Used for exploration items and other consumables that need global usage
    /// </summary>
    [SpellHandler(eSpellType.SimpleUseItem)]
    public class SimpleUseItemSpellHandler : SpellHandler
    {
        public SimpleUseItemSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

        public override void OnEffectStart(GameSpellEffect effect)
        {
            base.OnEffectStart(effect);

            if (!(m_caster is GamePlayer player))
                return;

            // Get the item that triggered this spell
            DbInventoryItem useItem = player.UseItem;
            if (useItem == null)
                return;

            // Try to cast as ExplorationKillItem first
            if (useItem is ExplorationKillItem explorationItem)
            {
                // Use the exploration item logic
                if (explorationItem.Use(player))
                {
                    // Item was successfully used, handled by the item itself
                    return;
                }
            }
            else
            {
                // Handle other item types that might need simple usage
                HandleGenericItemUse(player, useItem);
            }
        }

        /// <summary>
        /// Handle generic item usage for non-exploration items
        /// </summary>
        private void HandleGenericItemUse(GamePlayer player, DbInventoryItem item)
        {
            // For other items, we can implement generic XP giving logic
            // or other effects based on item properties
            
            // Example: Give XP based on item level
            if (item.Level > 0)
            {
                /*
                long xpAmount = GameServer.ServerRules.GetExperienceForLiving(player.Level) / 10; // 1/10th of yellow mob XP
                player.GainExperience(eXPSource.XPItem, xpAmount);
                
                player.Out.SendMessage($"You use {item.Name} and gain experience!", 
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                */
                
                // Remove one item from stack
                player.Inventory.RemoveCountFromStack(item, 1);
            }
        }

        public override int OnEffectExpires(GameSpellEffect effect, bool noMessages)
        {
            // No ongoing effect, immediate consumption
            return 0;
        }

        public override bool HasPositiveEffect => true;
        public override bool IsUnPurgeAble => true;
    }
}