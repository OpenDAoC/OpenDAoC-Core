using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DOL.GS.ServerRules
{
    /// <summary>
    /// One group member's XP breakdown for a single NPC kill.
    /// Only allocated when the `log_group_xp_audit` server property is enabled.
    /// </summary>
    public class GroupXpAuditEntry
    {
        public GamePlayer Player { get; set; }
        public Group Group { get; set; }

        /// <summary>
        /// Position of this player in the reward loop of `AbstractServerRules.OnNpcKilled`.
        /// Note that this is the enumeration order of the NPC's XP gainers, which is not necessarily the group order.
        /// </summary>
        public int ProcessingIndex { get; set; }

        /// <summary>Group window slot (0 is the leader).</summary>
        public byte GroupIndex { get; set; }

        public int Level { get; set; }
        public int LevelToUse { get; set; }

        /// <summary>Mob XP after group scaling, before the solo XP cap and before the damage share is applied.</summary>
        public long BaseXpBeforeCap { get; set; }
        public long XpCap { get; set; }
        public long BaseXpAfterCap { get; set; }
        public long BaseXpAfterDamage { get; set; }
        public double DamagePercent { get; set; }

        /// <summary>
        /// Con color of the NPC to the group's highest level player, as evaluated during this player's award.
        /// This is re-evaluated per player, so it can change mid-kill if the highest level player levels up.
        /// </summary>
        public ConColor HighestLevelPlayerConColor { get; set; } = ConColor.Unknown;
        public string HighestLevelPlayerName { get; set; }

        public long CampBonus { get; set; }
        public long GroupBonus { get; set; }
        public long GuildBonus { get; set; }
        public long BafBonus { get; set; }
        public long OutpostBonus { get; set; }
        public long XpChargeBonus { get; set; }
        public int DownlevelXpPenaltyPercent { get; set; }

        public long TotalReward { get; set; }
        public int LevelBefore { get; set; }
        public int LevelAfter { get; set; }

        /// <summary>Set when the reward was abandoned early, naming the check that stopped it. Null when the player was awarded normally.</summary>
        public string StoppedAt { get; set; }
    }

    /// <summary>
    /// Formats <see cref="GroupXpAuditEntry"/> batches into a single log block per group and per kill.
    /// Used to diagnose XP discrepancies between members of the same group, which should normally be
    /// awarded the same base XP for a given kill.
    /// </summary>
    public static class GroupXpAudit
    {
        /// <summary>
        /// Base XP is derived from group-wide state (the group's damage share, eligible member count and scaling
        /// factor), so it should be identical for every member of a group on a given kill. A kill where it isn't
        /// means something read per-player or mid-loop mutated state that should have been constant.
        /// </summary>
        public static bool HasVaryingBaseXp(List<GroupXpAuditEntry> entries)
        {
            for (int i = 1; i < entries.Count; i++)
            {
                if (entries[i].BaseXpBeforeCap != entries[0].BaseXpBeforeCap)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// The con color of the NPC to the group's highest level player is group-wide state, but it is re-evaluated
        /// for each member during the reward loop. It varying within one kill means the highest level player's level
        /// changed partway through, which penalises every member awarded after them.
        /// </summary>
        public static bool HasVaryingConColor(List<GroupXpAuditEntry> entries)
        {
            for (int i = 1; i < entries.Count; i++)
            {
                if (entries[i].HighestLevelPlayerConColor != entries[0].HighestLevelPlayerConColor)
                    return true;
            }

            return false;
        }

        public static string Format(GameNPC killedNpc, double npcTotalDamage, List<GroupXpAuditEntry> entries)
        {
            // Formats are kept inside the interpolated strings and paired with the invariant culture overload of
            // `Append`, so each value is written straight into the builder rather than through a throwaway string.
            CultureInfo format = CultureInfo.InvariantCulture;
            StringBuilder builder = new();

            bool baseXpVaries = HasVaryingBaseXp(entries);
            bool conColorVaries = HasVaryingConColor(entries);

            GroupXpAuditEntry first = entries[0];
            string groupLeader = first.Group?.Leader?.Name ?? "?";

            builder.Append(format, $"[GroupXpAudit] mob={killedNpc.Name}(lvl {killedNpc.Level}) zone={killedNpc.CurrentZone?.Description ?? "?"}");
            builder.Append(format, $" npcXpValue={killedNpc.ExperienceValue:N0} npcTotalDamage={npcTotalDamage:0.##}");
            builder.Append(format, $" leader={groupLeader} auditedMembers={entries.Count}");
            builder.Append(format, $" baseXpVaries={baseXpVaries} conColorVaries={conColorVaries}");

            foreach (GroupXpAuditEntry entry in entries)
            {
                builder.AppendLine();
                builder.Append(format, $"  #{entry.ProcessingIndex} slot={entry.GroupIndex} {entry.Player?.Name}");
                builder.Append(format, $" lvl={entry.Level}/{entry.LevelToUse}");
                builder.Append(format, $" baseXp={entry.BaseXpBeforeCap:N0}");
                builder.Append(format, $" cap={entry.XpCap:N0}");
                builder.Append(format, $" afterCap={entry.BaseXpAfterCap:N0}");
                builder.Append(format, $" afterDmg={entry.BaseXpAfterDamage:N0}");
                builder.Append(format, $" dmg={entry.DamagePercent * 100:0.##}%");
                builder.Append(format, $" con={entry.HighestLevelPlayerConColor} high={entry.HighestLevelPlayerName ?? "?"}");
                builder.Append(format, $" camp={entry.CampBonus:N0}");
                builder.Append(format, $" group={entry.GroupBonus:N0}");
                builder.Append(format, $" guild={entry.GuildBonus:N0}");
                builder.Append(format, $" baf={entry.BafBonus:N0}");
                builder.Append(format, $" outpost={entry.OutpostBonus:N0}");
                builder.Append(format, $" xpCharge={entry.XpChargeBonus:N0}");
                builder.Append(format, $" dlPenalty={entry.DownlevelXpPenaltyPercent}%");
                builder.Append(format, $" total={entry.TotalReward:N0}");

                if (entry.LevelAfter != entry.LevelBefore)
                    builder.Append(format, $" DINGED={entry.LevelBefore}->{entry.LevelAfter}");

                if (entry.StoppedAt != null)
                    builder.Append(format, $" STOPPED={entry.StoppedAt}");
            }

            return builder.ToString();
        }
    }
}
