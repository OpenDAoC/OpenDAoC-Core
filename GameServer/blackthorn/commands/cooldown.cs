using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&cooldown",
        ePrivLevel.Player,
        "Shows your active item reuse timers and the potions in your inventory",
        "/cooldown")]
    public class CooldownCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;
            if (player == null)
                return;

            if (IsSpammingCommand(player, "cooldown", 1000))
                return;

            ShowItemCooldowns(player);
            ShowPotions(player);
        }

        private void ShowItemCooldowns(GamePlayer player)
        {
            List<string> onCooldown = new();
            HashSet<string> reportedTemplates = new();

            IEnumerable<DbInventoryItem> items = player.Inventory
                .GetItemRange(eInventorySlot.MinEquipable, eInventorySlot.MaxEquipable)
                .Concat(player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack));

            foreach (DbInventoryItem item in items)
            {
                if (item == null || item.CanUseEvery <= 0 || (item.MaxCharges <= 0 && item.MaxCharges1 <= 0))
                    continue;

                // Potions use a separate shared spell timer, reported in ShowPotions instead.
                if (IsPotion(item))
                    continue;

                if (!reportedTemplates.Add(item.Id_nb))
                    continue;

                // Reuse timers are tracked per item template, not per item instance.
                long itemDelay = player.TempProperties.GetProperty<long>(GamePlayer.ITEM_REUSE_DELAY_PREFIX + item.Id_nb);
                if (itemDelay == 0)
                    continue;

                long itemReuse = (long)item.CanUseEvery * 1000;
                long remaining = itemReuse - (player.CurrentRegion.Time - itemDelay);
                if (remaining > 0)
                    onCooldown.Add($"{item.Name}: {FormatDuration(remaining)}");
            }

            player.Out.SendMessage("=== Item Cooldowns ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            if (onCooldown.Count == 0)
            {
                player.Out.SendMessage("None of your items are on cooldown.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            foreach (string line in onCooldown)
                player.Out.SendMessage(line, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private void ShowPotions(GamePlayer player)
        {
            List<DbInventoryItem> potions = player.Inventory
                .GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                .Where(IsPotion)
                .ToList();

            player.Out.SendMessage("=== Potions ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            if (potions.Count == 0)
            {
                player.Out.SendMessage("You have no potions in your inventory.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            foreach (DbInventoryItem potion in potions)
            {
                string status = "ready";
                Spell spell = GetPotionSpell(potion);

                if (spell != null)
                {
                    long nextAvail = player.TempProperties.GetProperty<long>($"{GamePlayer.NEXT_POTION_AVAIL_TIME}_Type{spell.SharedTimerGroup}");
                    long remaining = nextAvail - player.CurrentRegion.Time;
                    if (remaining > 0)
                        status = $"{FormatDuration(remaining)} remaining";
                }

                eChatType chatType = status == "ready" ? eChatType.CT_Loot : eChatType.CT_Important;
                player.Out.SendMessage($"{potion.Name} x{potion.Count} (charges: {potion.Charges}/{potion.MaxCharges}) - {status}", chatType, eChatLoc.CL_SystemWindow);
            }
        }

        // Mirrors the potion check in GamePlayer.UseSlot: a backpack-usable magical item
        // with charges, using either the Potions or Item Effects spell line (Item_Type 40/41).
        private static bool IsPotion(DbInventoryItem item)
        {
            return item != null
                && item.Object_Type == (int)eObjectType.Magical
                && (item.Item_Type == (int)eInventorySlot.FirstBackpack || item.Item_Type == 41)
                && item.SpellID > 0
                && item.Charges > 0;
        }

        private static Spell GetPotionSpell(DbInventoryItem potion)
        {
            SpellLine potionEffectLine = SkillBase.GetSpellLine(potion.Item_Type == 41
                ? GlobalSpellsLines.Item_Effects
                : GlobalSpellsLines.Potions_Effects);

            return potionEffectLine == null ? null : SkillBase.FindSpell(potion.SpellID, potionEffectLine);
        }

        private static string FormatDuration(long milliseconds)
        {
            long totalSeconds = Math.Max(0, milliseconds / 1000);
            long minutes = totalSeconds / 60;
            long seconds = totalSeconds % 60;
            return minutes > 0 ? $"{minutes}m {seconds}s" : $"{seconds}s";
        }
    }
}
