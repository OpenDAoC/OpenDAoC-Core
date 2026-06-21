using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Services;

namespace DOL.GS
{
    public class DarknessFallsSealConverter : GameNPC
    {
        private const string EmeraldSeal = "EmeraldSeal";
        private const string SapphireSeal = "SapphireSeal";
        private const string DiamondSeal = "DiamondSeal";

        private static readonly string[] SealIds = { EmeraldSeal, SapphireSeal, DiamondSeal };
        private static readonly object SealTemplateLock = new();
        private static Dictionary<string, DbItemTemplate> _sealTemplates;

        private static readonly ConversionRule[] ConversionRules =
        {
            new("emerald diamond", EmeraldSeal, DiamondSeal, 15),
            new("emerald sapphire", EmeraldSeal, SapphireSeal, 5),
            new("sapphire diamond", SapphireSeal, DiamondSeal, 3)
        };

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            SayTo(player, "I can bind the lesser seals of Darkness Falls into greater marks: [emerald diamond], [emerald sapphire], or [sapphire diamond].");
            return true;
        }

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (!base.WhisperReceive(source, text) || source is not GamePlayer player)
                return false;

            ConversionRule rule = ConversionRules.FirstOrDefault(r => string.Equals(r.Command, text, StringComparison.OrdinalIgnoreCase));
            if (rule == null)
                return false;

            ConvertSeals(player, rule);
            return true;
        }

        private void ConvertSeals(GamePlayer player, ConversionRule rule)
        {
            if (!player.IsWithinRadius(this, WorldMgr.INTERACT_DISTANCE))
            {
                SayTo(player, $"You are too far away to trade seals with {GetName(0, false)}.");
                return;
            }

            if (!TryLoadSealTemplates(out string templateError))
            {
                SayTo(player, templateError);
                return;
            }

            DbItemTemplate sourceTemplate = _sealTemplates[rule.SourceSealId];
            DbItemTemplate targetTemplate = _sealTemplates[rule.TargetSealId];
            List<DbInventoryItem> backpackItems = player.Inventory
                .GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                .Where(item => item != null)
                .ToList();

            List<DbInventoryItem> sourceSeals = backpackItems
                .Where(item => string.Equals(item.Id_nb, rule.SourceSealId, StringComparison.Ordinal))
                .ToList();

            int available = sourceSeals.Sum(item => item.Count);
            int outputCount = available / rule.SourceCount;
            if (outputCount <= 0)
            {
                SayTo(player, $"You need {rule.SourceCount} {sourceTemplate.Name} to receive 1 {targetTemplate.Name}. You have {available}.");
                return;
            }

            int consumedCount = outputCount * rule.SourceCount;
            if (!CanFitReward(backpackItems, sourceSeals, consumedCount, targetTemplate, outputCount))
            {
                SayTo(player, $"You need more backpack space to receive {outputCount} {targetTemplate.Name}.");
                return;
            }

            if (!player.Inventory.RemoveTemplate(rule.SourceSealId, consumedCount, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                SayTo(player, "I could not take the seals from your backpack.");
                return;
            }

            InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, sourceTemplate, consumedCount);

            if (!player.Inventory.AddTemplate(GameInventoryItem.Create(targetTemplate), outputCount, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                player.Inventory.AddTemplate(GameInventoryItem.Create(sourceTemplate), consumedCount, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                SayTo(player, "I could not place the converted seals in your backpack, so your original seals were returned.");
                return;
            }

            InventoryLogging.LogInventoryAction(this, player, eInventoryActionType.Merchant, targetTemplate, outputCount);
            SayTo(player, $"I have converted {consumedCount} {sourceTemplate.Name} into {outputCount} {targetTemplate.Name}.");

            AuditLogService.Record(player, AuditLogService.DarknessFallsSealConverted, new
            {
                player = AuditLogService.SnapshotPlayer(player),
                npc = new
                {
                    name = Name,
                    objectId = InternalID,
                    regionId = CurrentRegionID,
                    x = X,
                    y = Y,
                    z = Z
                },
                conversion = new
                {
                    sourceSealId = rule.SourceSealId,
                    sourceSealName = sourceTemplate.Name,
                    sourceCount = consumedCount,
                    targetSealId = rule.TargetSealId,
                    targetSealName = targetTemplate.Name,
                    targetCount = outputCount,
                    rateSourceCount = rule.SourceCount,
                    rateTargetCount = 1
                },
                sourceSeal = AuditLogService.SnapshotItem(sourceTemplate),
                targetSeal = AuditLogService.SnapshotItem(targetTemplate)
            });
        }

        private static bool TryLoadSealTemplates(out string error)
        {
            error = null;
            if (_sealTemplates != null)
                return true;

            lock (SealTemplateLock)
            {
                if (_sealTemplates != null)
                    return true;

                Dictionary<string, DbItemTemplate> templates = GameServer.Database
                    .SelectObjects<DbItemTemplate>(DB.Column("Id_nb").IsIn(SealIds))
                    .ToDictionary(template => template.Id_nb, StringComparer.Ordinal);

                string missing = string.Join(", ", SealIds.Where(id => !templates.ContainsKey(id)));
                if (!string.IsNullOrEmpty(missing))
                {
                    error = $"Seal conversion is unavailable because these item templates are missing: {missing}.";
                    return false;
                }

                _sealTemplates = templates;
                return true;
            }
        }

        private static bool CanFitReward(List<DbInventoryItem> backpackItems, List<DbInventoryItem> sourceSeals, int consumedCount, DbItemTemplate targetTemplate, int outputCount)
        {
            int targetCapacity = backpackItems
                .Where(item => string.Equals(item.Id_nb, targetTemplate.Id_nb, StringComparison.Ordinal))
                .Sum(item => Math.Max(0, item.MaxCount - item.Count));

            int remainingConsumed = consumedCount;
            int emptiedSourceSlots = 0;
            foreach (DbInventoryItem sourceSeal in sourceSeals)
            {
                int taken = Math.Min(remainingConsumed, sourceSeal.Count);
                if (taken >= sourceSeal.Count)
                    emptiedSourceSlots++;

                remainingConsumed -= taken;
                if (remainingConsumed <= 0)
                    break;
            }

            int occupiedBackpackSlots = backpackItems
                .Select(item => item.SlotPosition)
                .Distinct()
                .Count();
            int backpackSlotCount = (int)eInventorySlot.LastBackpack - (int)eInventorySlot.FirstBackpack + 1;
            int emptySlots = Math.Max(0, backpackSlotCount - occupiedBackpackSlots);
            targetCapacity += (emptySlots + emptiedSourceSlots) * targetTemplate.MaxCount;

            return targetCapacity >= outputCount;
        }

        private static void SayTo(GamePlayer player, string message)
        {
            player.Out.SendMessage(message, eChatType.CT_Say, eChatLoc.CL_ChatWindow);
        }

        private sealed class ConversionRule
        {
            public ConversionRule(string command, string sourceSealId, string targetSealId, int sourceCount)
            {
                Command = command;
                SourceSealId = sourceSealId;
                TargetSealId = targetSealId;
                SourceCount = sourceCount;
            }

            public string Command { get; }
            public string SourceSealId { get; }
            public string TargetSealId { get; }
            public int SourceCount { get; }
        }
    }
}
