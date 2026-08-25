using System;
using DOL.GS;

namespace DOL.Events
{
    public class GainedExperienceEventArgs : EventArgs
    {
        public long ExpBase { get; }
        public long ExpCampBonus { get; }
        public long ExpGroupBonus { get; }
        public long ExpGuildBonus { get; }
        public long ExpBafBonus { get; }
        public long ExpOutpostBonus { get; }
        public long ExpXpChargeBonus { get; }
        public long AppliedXpChargeBonus { get; internal set; }
        public long ExpTotal { get; }
        public bool SendMessage { get; }
        public bool AllowMultiply { get; }
        public eXPSource XPSource { get; }

        public double CampBonusPercent { get; }
        public double GroupBonusPercent { get; }
        public double GuildBonusPercent { get; }
        public double BafBonusPercent { get; }
        public double OutputBonusPercent { get; }
        public int DownlevelXpPenaltyPercent { get; }

        public GameLiving Source { get; }

        public GainedExperienceEventArgs(GameLiving source, long expBase, long expCampBonus, long expGroupBonus, long expGuildBonus, long expBafBonus, long expOutpostBonus, bool sendMessage, bool allowMultiply, eXPSource xpSource,
            double campBonusPercent = 0.0, double groupBonusPercent = 0.0, double guildBonusPercent = 0.0, double bafBonusPercent = 0.0, double outpostBonusPercent = 0.0,
            int downlevelXpPenaltyPercent = 0, long expXpChargeBonus = 0)
        {
            Source = source;
            ExpBase = expBase;
            ExpCampBonus = expCampBonus;
            ExpGroupBonus = expGroupBonus;
            ExpGuildBonus = expGuildBonus;
            ExpBafBonus = expBafBonus;
            ExpOutpostBonus = expOutpostBonus;
            ExpXpChargeBonus = Math.Max(0, expXpChargeBonus);
            AppliedXpChargeBonus = ExpXpChargeBonus;
            ExpTotal = expBase + expCampBonus + expGroupBonus + expGuildBonus + expBafBonus + expOutpostBonus + ExpXpChargeBonus; // Needs to be updated every time a new bonus is added.
            SendMessage = sendMessage;
            AllowMultiply = allowMultiply;
            XPSource = xpSource;
            CampBonusPercent = campBonusPercent;
            GroupBonusPercent = groupBonusPercent;
            GuildBonusPercent = guildBonusPercent;
            BafBonusPercent = bafBonusPercent;
            OutputBonusPercent = outpostBonusPercent;
            DownlevelXpPenaltyPercent = downlevelXpPenaltyPercent;
        }
    }
}
