using System;
using Blackthorn.GS;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public static class RestedExperienceUtil
    {
        public const int MINIMUM_XP_LEVEL = 5;

        private const float HOURS_FOR_FULL_RESTED_BUFFER = 168f;

        // Maximum rested buffer units a player can accumulate.
        public const long MAX_RESTED_BUFFER = 50000;

        // How much larger the pool is for a player holding the RestedIncrease standing bonus, before relics.
        public const double RESTED_INCREASE_MULTIPLIER = 2.0;

        // Base values for buffer drain calculations.
        private const long RP_PER_KILL_ESTIMATE = 1000;
        private const long BP_PER_KILL_ESTIMATE = 100;

        public static float CalculateBonus(double timeInHours)
        {
            if (timeInHours < 0)
                return 0f;

            // Rested bonus now scales linearly with offline time up to one full week.
            float bonus = 500f * (float)(timeInHours / HOURS_FOR_FULL_RESTED_BUFFER);
            return Math.Min(500f, bonus);
        }

        /// <summary>
        /// The largest buffer this player may hold. Realm standing is earned separately in each
        /// realm, so the bonus is read for the realm the character is actually playing rather than
        /// for the account as a whole.
        /// </summary>
        public static long GetMaxRestedBuffer(GamePlayer player)
        {
            if (!RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.RestedIncrease, value: out _))
                return MAX_RESTED_BUFFER;

            return (long) (MAX_RESTED_BUFFER * GetRestedIncreaseMultiplier(relicFactor: RelicMgr.GetStandingFactor(player.Realm)));
        }

        /// <summary>
        /// How many times the usual size the pool is for a holder of the RestedIncrease bonus. The
        /// realm's relics scale what the bonus adds, so a factor of 1.2 makes a doubled pool 2.2 times.
        /// </summary>
        public static double GetRestedIncreaseMultiplier(double relicFactor)
        {
            return RelicBonusPolicy.ScaleMultiplier(value: RESTED_INCREASE_MULTIPLIER, factor: relicFactor);
        }

        /// <summary>
        /// Offline hours needed to fill this player's pool from empty. The pool fills at a fixed
        /// rate per hour, so a larger pool takes proportionally longer rather than filling faster.
        /// </summary>
        public static double GetHoursToFillBuffer(GamePlayer player)
        {
            return HOURS_FOR_FULL_RESTED_BUFFER * ((double) GetMaxRestedBuffer(player) / MAX_RESTED_BUFFER);
        }

        /// <summary>How full this player's pool is, as a percentage of what they may hold.</summary>
        public static double GetBufferPercentage(GamePlayer player)
        {
            if (player?.RestedExperience == null)
                return 0.0;

            double percentage = (player.RestedExperience.RestedBuffer / (double) GetMaxRestedBuffer(player)) * 100.0;

            // A player who gave up the bonus keeps what they had, so the reading can overshoot until it drains.
            return Math.Min(100.0, percentage);
        }

        /// <summary>
        /// Buffer earned by one offline stretch. The rate per hour is fixed, so a player whose pool
        /// is larger keeps earning past the week that fills the base pool rather than filling at
        /// twice the speed. <paramref name="fillRate"/> is the one thing that moves the rate itself,
        /// where 1.0 is the ordinary pace.
        /// </summary>
        public static long CalculateBufferToAdd(double timeInHours, long maxBuffer, double fillRate = 1.0)
        {
            if (timeInHours <= 0)
                return 0;

            double earned = MAX_RESTED_BUFFER * (timeInHours / HOURS_FOR_FULL_RESTED_BUFFER) * fillRate;
            return (long) Math.Min(maxBuffer, earned);
        }

        public static long GetXpForLevel(int level)
        {
            return GameServer.ServerRules.GetExperienceForLiving(level);
        }
        
        public static void ApplyRestedExperience(GamePlayer player)
        {
            if (CharacterModeRules.IsRaceTo50(player))
            {
                return;
            }

            if (player.RestedExperience.LastLogoutTime == DateTime.MinValue)
            {
                return;
            }

            TimeSpan offlineDuration = DateTime.Now - player.RestedExperience.LastLogoutTime;
            long maxBuffer = GetMaxRestedBuffer(player);
            double offlineHours = offlineDuration.TotalHours;
            if (RecruitAFriendService.HasBonus(player))
                offlineHours *= RecruitAFriendService.BOOSTED_REFILL_MULTIPLIER;

            // The player is standing where they logged out, so asking here is asking where the time
            // was spent.
            long bufferToAdd = CalculateBufferToAdd(offlineHours, maxBuffer, HomeTurfPolicy.GetRestedFillRate(player));

            // The offline stretch is now paid for, so move the reference forward and store it at once.
            // Otherwise a session that ends without a clean quit (link death, crash) leaves the old
            // logout time in the database and the same stretch is credited again on the next login.
            player.RestedExperience.LastLogoutTime = DateTime.Now;

            if (bufferToAdd > 0)
            {
                player.RestedExperience.RestedBuffer += bufferToAdd;
                if (player.RestedExperience.RestedBuffer > maxBuffer)
                {
                    player.RestedExperience.RestedBuffer = maxBuffer;
                }

                player.Out.SendMessage("You have accumulated a rested bonus! You will now receive bonus progression.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            GameServer.Database.SaveObject(player.RestedExperience);
        }
        
        /// <summary>A character's rested pool as the character select screen shows it.</summary>
        public readonly record struct RestedProjection(
            double Percentage,
            double HoursToFull,
            int BonusPercent,
            bool LargerPool,
            bool FasterFill,
            bool RecruitBoost);

        /// <summary>
        /// How full a character's pool will be when it next logs in, for the character select screen
        /// where there is no player: the stored buffer plus the offline stretch
        /// <see cref="ApplyRestedExperience"/> will credit, judged from where the character logged
        /// out, and how long it would take to fill from there offline. Null for a character that
        /// earns no rested bonus.
        /// </summary>
        public static RestedProjection? GetProjectedRested(string accountName, DbCoreCharacter character, DbRestedExperience rested)
        {
            if (character == null || (((CharacterMode) character.CharacterModes) & CharacterMode.RaceTo50) != CharacterMode.None)
                return null;

            eRealm realm = (eRealm) character.Realm;
            bool largerPool = RealmStandingBonusMgr.IsEligibleFor(accountName: accountName, realm: realm, bonus: EStandingBonus.RestedIncrease, value: out _);
            long maxBuffer = largerPool
                ? (long) (MAX_RESTED_BUFFER * GetRestedIncreaseMultiplier(relicFactor: RelicMgr.GetStandingFactor(realm)))
                : MAX_RESTED_BUFFER;
            bool recruitBoost = RecruitAFriendService.GetBonusExpiry(accountName) > DateTime.Now;
            double fillRate = GetRestedFillRate(accountName, character);
            double refill = recruitBoost ? RecruitAFriendService.BOOSTED_REFILL_MULTIPLIER : 1.0;

            long buffer = rested?.RestedBuffer ?? 0;
            if (rested != null && rested.LastLogoutTime != DateTime.MinValue)
            {
                double offlineHours = (DateTime.Now - rested.LastLogoutTime).TotalHours * refill;
                buffer = Math.Min(maxBuffer, buffer + CalculateBufferToAdd(offlineHours, maxBuffer, fillRate));
            }

            // CalculateBufferToAdd earns MAX_RESTED_BUFFER per HOURS_FOR_FULL_RESTED_BUFFER at a fill
            // rate of 1, whatever the pool's size.
            double perHour = MAX_RESTED_BUFFER / HOURS_FOR_FULL_RESTED_BUFFER * fillRate * refill;
            double hoursToFull = buffer >= maxBuffer || perHour <= 0 ? 0 : (maxBuffer - buffer) / perHour;

            return new RestedProjection(
                Percentage: Math.Min(100.0, buffer / (double) maxBuffer * 100.0),
                HoursToFull: hoursToFull,
                BonusPercent: recruitBoost ? RecruitAFriendService.BOOSTED_RESTED_PERCENT : RecruitAFriendService.NORMAL_RESTED_PERCENT,
                LargerPool: largerPool,
                FasterFill: fillRate > RealmStandingBonusMgr.NoBonus,
                RecruitBoost: recruitBoost);
        }

        // HomeTurfPolicy.GetRestedFillRate for a character that is not in the world.
        private static double GetRestedFillRate(string accountName, DbCoreCharacter character)
        {
            if (!RealmStandingBonusMgr.IsEligibleFor(accountName: accountName, realm: (eRealm) character.Realm, bonus: EStandingBonus.HomeTurf, value: out double held))
                return RealmStandingBonusMgr.NoBonus;

            ushort regionId = (ushort) character.Region;
            if (WorldMgr.GetRegion(regionId)?.IsCapitalCity == true ||
                QuestGenTimer.FindTownInfluenceController(regionId, character.Xpos, character.Ypos, character.Zpos) != null)
                return held;

            return RealmStandingBonusMgr.NoBonus;
        }

        public static long CalculateXPDrain(GamePlayer player, long bonusXP)
        {
            long xpPerKill = GetXpForLevel(player.Level);
            if (xpPerKill == 0) return 0;
            double bufferPerXP = (double)MAX_RESTED_BUFFER / (xpPerKill * 50);
            return (long)(bonusXP * bufferPerXP);
        }

        public static long CalculateRPDrain(long bonusRP)
        {
            double bufferPerRP = (double)MAX_RESTED_BUFFER / (RP_PER_KILL_ESTIMATE * 5);
            return (long)(bonusRP * bufferPerRP);
        }

        public static long CalculateBPDrain(long bonusBP)
        {
            double bufferPerBP = (double)MAX_RESTED_BUFFER / (BP_PER_KILL_ESTIMATE * 50);
            return (long)(bonusBP * bufferPerBP);
        }
    }
} 
