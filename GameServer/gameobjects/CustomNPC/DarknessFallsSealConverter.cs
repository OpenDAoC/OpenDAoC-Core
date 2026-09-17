using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.Services;

namespace DOL.GS
{
    public class DarknessFallsSealConverter : GameNPC
    {
        // The rules name the canonical ids; the fiery and daemon variants spend as the same tier
        // via DarknessFallsSeals.
        private const string EmeraldSeal = DarknessFallsSeals.Emerald;
        private const string SapphireSeal = DarknessFallsSeals.Sapphire;
        private const string DiamondSeal = DarknessFallsSeals.Diamond;
        private const string PendingConversionProperty = "DarknessFallsSealConverter.PendingConversion";
        private const string ConfirmCommand = "confirm seal conversion";
        private const string CancelCommand = "cancel seal conversion";
        private static readonly TimeSpan ConfirmationTimeout = TimeSpan.FromSeconds(30);

        private static readonly string[] SealIds = { EmeraldSeal, SapphireSeal, DiamondSeal };
        private static readonly object SealTemplateLock = new();
        private static Dictionary<string, DbItemTemplate> _sealTemplates;

        private static readonly ConversionRule[] ConversionRules =
        {
            new("emerald seal to diamond seal", EmeraldSeal, DiamondSeal, 15, "emerald diamond"),
            new("emerald seal to sapphire seal", EmeraldSeal, SapphireSeal, 5, "emerald sapphire"),
            new("sapphire seal to diamond seal", SapphireSeal, DiamondSeal, 3, "sapphire diamond")
        };

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            SayTo(player, "I can bind the lesser seals of Darkness Falls into greater marks: [emerald seal to diamond seal], [emerald seal to sapphire seal], or [sapphire seal to diamond seal].");
            return true;
        }

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (!base.WhisperReceive(source, text) || source is not GamePlayer player)
                return false;

            if (string.Equals(text, ConfirmCommand, StringComparison.OrdinalIgnoreCase))
            {
                ConfirmPendingConversion(player);
                return true;
            }

            if (string.Equals(text, CancelCommand, StringComparison.OrdinalIgnoreCase))
            {
                player.TempProperties.RemoveProperty(PendingConversionProperty);
                SayTo(player, "Very well. No seals were converted.");
                return true;
            }

            ConversionRule rule = ConversionRules.FirstOrDefault(r => r.Matches(text));
            if (rule == null)
                return false;

            AskForConfirmation(player, rule);
            return true;
        }

        private void AskForConfirmation(GamePlayer player, ConversionRule rule)
        {
            if (!TryCreateConversionPlan(player, rule, out ConversionPlan plan, out string error))
            {
                player.TempProperties.RemoveProperty(PendingConversionProperty);
                SayTo(player, error);
                return;
            }

            player.TempProperties.SetProperty(PendingConversionProperty, new PendingConversion(InternalID, rule.Command, DateTime.UtcNow));
            SayTo(player, $"This will convert {plan.ConsumedCount} {plan.SourceTemplate.Name} into {plan.OutputCount} {plan.TargetTemplate.Name}. No seals have been changed yet. Click [confirm seal conversion] to proceed, or [cancel seal conversion] to stop.");
        }

        private void ConfirmPendingConversion(GamePlayer player)
        {
            PendingConversion pending = player.TempProperties.GetProperty<PendingConversion>(PendingConversionProperty, null);
            if (pending == null)
            {
                SayTo(player, "No seal conversion is waiting for confirmation.");
                return;
            }

            player.TempProperties.RemoveProperty(PendingConversionProperty);

            if (DateTime.UtcNow - pending.CreatedAt > ConfirmationTimeout)
            {
                SayTo(player, "That seal conversion confirmation expired. Choose a conversion again.");
                return;
            }

            if (!string.Equals(pending.NpcInternalId, InternalID, StringComparison.Ordinal))
            {
                SayTo(player, "That confirmation was for another seal converter. Choose a conversion here first.");
                return;
            }

            ConversionRule rule = ConversionRules.FirstOrDefault(r => string.Equals(r.Command, pending.Command, StringComparison.Ordinal));
            if (rule == null)
            {
                SayTo(player, "That seal conversion is no longer available.");
                return;
            }

            ConvertSeals(player, rule);
        }

        private void ConvertSeals(GamePlayer player, ConversionRule rule)
        {
            if (!TryCreateConversionPlan(player, rule, out ConversionPlan plan, out string error))
            {
                SayTo(player, error);
                return;
            }

            int remaining = plan.ConsumedCount;
            int removedSoFar = 0;

            foreach (string acceptedId in DarknessFallsSeals.GetAcceptedIds(rule.SourceSealId))
            {
                int take = Math.Min(remaining, player.Inventory.CountItemTemplate(acceptedId, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack));
                if (take <= 0)
                    continue;

                if (!player.Inventory.RemoveTemplate(acceptedId, take, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    if (removedSoFar > 0)
                        player.Inventory.AddTemplate(GameInventoryItem.Create(plan.SourceTemplate), removedSoFar, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

                    SayTo(player, "I could not take the seals from your backpack.");
                    return;
                }

                removedSoFar += take;
                remaining -= take;
                if (remaining <= 0)
                    break;
            }

            if (remaining > 0)
            {
                if (removedSoFar > 0)
                    player.Inventory.AddTemplate(GameInventoryItem.Create(plan.SourceTemplate), removedSoFar, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

                SayTo(player, "I could not take the seals from your backpack.");
                return;
            }

            InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, plan.SourceTemplate, plan.ConsumedCount);

            if (!player.Inventory.AddTemplate(GameInventoryItem.Create(plan.TargetTemplate), plan.OutputCount, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                player.Inventory.AddTemplate(GameInventoryItem.Create(plan.SourceTemplate), plan.ConsumedCount, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                SayTo(player, "I could not place the converted seals in your backpack, so your original seals were returned.");
                return;
            }

            InventoryLogging.LogInventoryAction(this, player, eInventoryActionType.Merchant, plan.TargetTemplate, plan.OutputCount);
            SayTo(player, $"I have converted {plan.ConsumedCount} {plan.SourceTemplate.Name} into {plan.OutputCount} {plan.TargetTemplate.Name}.");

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
                    sourceSealName = plan.SourceTemplate.Name,
                    sourceCount = plan.ConsumedCount,
                    targetSealId = rule.TargetSealId,
                    targetSealName = plan.TargetTemplate.Name,
                    targetCount = plan.OutputCount,
                    rateSourceCount = rule.SourceCount,
                    rateTargetCount = 1
                },
                sourceSeal = AuditLogService.SnapshotItem(plan.SourceTemplate),
                targetSeal = AuditLogService.SnapshotItem(plan.TargetTemplate)
            });
        }

        private bool TryCreateConversionPlan(GamePlayer player, ConversionRule rule, out ConversionPlan plan, out string error)
        {
            plan = null;
            error = null;

            if (!player.IsWithinRadius(this, WorldMgr.INTERACT_DISTANCE))
            {
                error = $"You are too far away to trade seals with {GetName(0, false)}.";
                return false;
            }

            if (!TryLoadSealTemplates(out string templateError))
            {
                error = templateError;
                return false;
            }

            DbItemTemplate sourceTemplate = _sealTemplates[rule.SourceSealId];
            DbItemTemplate targetTemplate = _sealTemplates[rule.TargetSealId];
            List<DbInventoryItem> backpackItems = player.Inventory
                .GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                .Where(item => item != null)
                .ToList();

            List<DbInventoryItem> sourceSeals = backpackItems
                .Where(item => DarknessFallsSeals.IsAcceptedSeal(rule.SourceSealId, item.Id_nb))
                .ToList();

            int available = sourceSeals.Sum(item => item.Count);
            int outputCount = available / rule.SourceCount;
            if (outputCount <= 0)
            {
                error = $"You need {rule.SourceCount} {sourceTemplate.Name} to receive 1 {targetTemplate.Name}. You have {available}.";
                return false;
            }

            int consumedCount = outputCount * rule.SourceCount;
            if (!CanFitReward(backpackItems, sourceSeals, consumedCount, targetTemplate, outputCount))
            {
                error = $"You need more backpack space to receive {outputCount} {targetTemplate.Name}.";
                return false;
            }

            plan = new ConversionPlan(sourceTemplate, targetTemplate, consumedCount, outputCount);
            return true;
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

        private sealed class ConversionRule
        {
            public ConversionRule(string command, string sourceSealId, string targetSealId, int sourceCount, params string[] aliases)
            {
                Command = command;
                SourceSealId = sourceSealId;
                TargetSealId = targetSealId;
                SourceCount = sourceCount;
                Aliases = aliases ?? Array.Empty<string>();
            }

            public string Command { get; }
            public string SourceSealId { get; }
            public string TargetSealId { get; }
            public int SourceCount { get; }
            public string[] Aliases { get; }

            public bool Matches(string text)
            {
                if (string.Equals(Command, text, StringComparison.OrdinalIgnoreCase))
                    return true;

                return Aliases.Any(alias => string.Equals(alias, text, StringComparison.OrdinalIgnoreCase));
            }
        }

        private sealed class ConversionPlan
        {
            public ConversionPlan(DbItemTemplate sourceTemplate, DbItemTemplate targetTemplate, int consumedCount, int outputCount)
            {
                SourceTemplate = sourceTemplate;
                TargetTemplate = targetTemplate;
                ConsumedCount = consumedCount;
                OutputCount = outputCount;
            }

            public DbItemTemplate SourceTemplate { get; }
            public DbItemTemplate TargetTemplate { get; }
            public int ConsumedCount { get; }
            public int OutputCount { get; }
        }

        private sealed class PendingConversion
        {
            public PendingConversion(string npcInternalId, string command, DateTime createdAt)
            {
                NpcInternalId = npcInternalId;
                Command = command;
                CreatedAt = createdAt;
            }

            public string NpcInternalId { get; }
            public string Command { get; }
            public DateTime CreatedAt { get; }
        }
    }
}
