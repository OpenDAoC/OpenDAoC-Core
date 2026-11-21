using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public sealed class FrontierParticipationService : GameServiceBase
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static long lastAwardTick = 0;

        private const int PLAYER_KILL_CONTRIBUTION = 25;
        private const int LORD_KILL_CONTRIBUTION = 100;
        private const int DIE_TO_PLAYER_CONTRIBUTION = 15;
        private const int WALL_REPAIR_CONTRIBUTION = 5;

        private static long AWARD_INTERVAL = Properties.FRONTIER_PARTICIPATION_AWARD_INTERVAL * 60000;

        public static long AwardIntervalMs => AWARD_INTERVAL;

        /// <summary>The base points the BT Map participation panel lists, in display order. Level and group size can change the real amount.</summary>
        public static readonly (string Key, int Points)[] DisplayRewards =
        {
            ("player", PLAYER_KILL_CONTRIBUTION),
            ("death", DIE_TO_PLAYER_CONTRIBUTION),
            ("lord", LORD_KILL_CONTRIBUTION),
        };

        public static long NextTick
        {
            get
            {
                return lastAwardTick + AWARD_INTERVAL;
            }
        }

        public static FrontierParticipationService Instance { get; }

        static FrontierParticipationService()
        {
            Instance = new();
        }

        public override void Tick()
        {
            if (lastAwardTick + AWARD_INTERVAL <= GameLoop.GameLoopTime)
            {
                List<BTPlayer> list = ClientService.Instance.GetPlayers()
                    .OfType<BTPlayer>()
                    .Where(bp => bp.FrontierParticipant?.TotalEffort > 0)
                    .ToList();
                
                
                Parallel.ForEach(list, player =>
                {
                    if (player == null) return;
                    FrontierParticipant participant = player.FrontierParticipant;

                    try
                    {
                        bool rewarded = ProcessAward(participant);
                        DecayParticipation(participant);
                        if (rewarded)
                        {
                            participant.Participator.Out.SendMessage(
                                $"Your war efforts have been rewarded with experience and realm points!\nYou now have a total of {participant.TotalEffort} contribution points.",
                                eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        }
                    }
                    catch (Exception e)
                    {
                        log.Error("Something went wrong with ParticipationService", e);
                        GameServiceUtils.HandleServiceException(e, ServiceName, player.Client, player);
                    }
                });

                lastAwardTick = GameLoop.GameLoopTime;
            } else
            {
                // log.Info($"Not enough time has passed since last award tick. Last award tick was at {lastAwardTick} and current time is {GameLoop.GameLoopTime}");
            }
        }

        /// <summary>Pays one contribution tick to a player right now, outside the timer. For GM tools and test seeds.</summary>
        public static bool AwardNow(BTPlayer player)
        {
            return player?.FrontierParticipant != null && ProcessAward(player.FrontierParticipant);
        }

        private static bool ProcessAward(FrontierParticipant part)
        {
            GamePlayer participant = part.Participator;
            int totalEffort = part.TotalEffort;
            if (participant == null || totalEffort < 1) return false;

            // Award the configured number of yellow-con mob kills, matching Thidranki participation.
            var baseXP = GameServer.ServerRules.GetExperienceForLiving(participant.Level) * Properties.FRONTIER_PARTICIPATION_YELLOW_MOB_WORTH;
            var baseRP = Properties.FRONTIER_PARTICIPATION_RP_REWARD;
            var baseGold = Properties.FRONTIER_PARTICIPATION_GOLD_REWARD;
            var baseBPs = Properties.FRONTIER_PARTICIPATION_BP_REWARD;

            var awardScalar = totalEffort switch
            {
                >= 90 => 1.0,
                >= 75 => 0.8 + 0.2 * (totalEffort - 75) / 15,
                >= 50 => 0.65 + 0.15 * (totalEffort - 50) / 25,
                >= 35 => 0.4 + 0.25 * (totalEffort - 35) / 15,
                >= 10 => 0.1 + 0.1 * (totalEffort - 10) / 25,
                _ => 0
            };

            var realmLevelModifiedRP = participant.RealmLevel switch
            {
                >= 70 => 1,
                <= 35 => baseRP,
                _ => (int)(baseRP * Math.Exp(-0.13 * (participant.RealmLevel - 35)))
            };

            // Keep ownership bonus, taken from the map as it stands when this tick pays.
            RealmOwnershipBonus.Result ownership = RealmOwnershipBonus.Calculate(participant.Realm);
            double ownershipMultiplier = ownership.Multiplier;

            var awardXP = (int)Math.Round(baseXP * awardScalar * ownershipMultiplier);
            var awardRP = (int)Math.Round(realmLevelModifiedRP * awardScalar * ownershipMultiplier);
            var awardGold = (int)Math.Round(baseGold * awardScalar * ownershipMultiplier);
            var awardBPs = (int)Math.Round(baseBPs * awardScalar * ownershipMultiplier);

            if(awardXP > 0) participant.GainExperience(eXPSource.Task, awardXP, false);
            if(awardRP > 0) participant.GainRealmPoints(awardRP, false);
            if(awardGold > 0) participant.AddMoney(EMoneySource.Participation, Money.GetMoney(0,0,awardGold,Util.Random(99),Util.Random(99)));
            if(awardBPs > 0) participant.GainBountyPoints(awardBPs, false);

            bool anyReward = awardXP > 0 || awardRP > 0 || awardGold > 0 || awardBPs > 0;

            if (anyReward)
            {
                participant.Out.SendMessage(ownership.Percent > 0
                        ? $"Keep ownership bonus: +{ownership.Percent}% ({string.Join("; ", ownership.Breakdown)})."
                        : "Keep ownership bonus: none. Hold a keep in each frontier, and every keep at home, for up to +20%.",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            // If player had contribution but received no rewards, provide debug information
            if (!anyReward && totalEffort >= 10)
            {
                participant.Out.SendMessage(
                    $"[BUG] Frontier participation awarded 0 rewards despite {totalEffort} contribution.\n" +
                    $"Please report this bug with the following details:\n" +
                    $"  Level: {participant.Level} | Realm Level: {participant.RealmLevel}\n" +
                    $"  Contribution: {totalEffort} | Effectiveness: {awardScalar * 100:F1}%\n" +
                    $"  Base: {baseRP}rp {baseBPs}bp {baseGold}g {baseXP}xp (RP after RL modifier: {realmLevelModifiedRP})\n" +
                    $"  Final: {awardRP}rp {awardBPs}bp {awardGold}g {awardXP}xp",
                    eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
            }

            return anyReward;
        }
        
        private static void DecayParticipation(FrontierParticipant part)
        {
            part.ApplyDecay(part.Participator != null && !part.Participator.CurrentZone.IsRvR);
            part.ResetKills();
        }

        private static void AddPlayerParticipation(FrontierParticipant killer, FrontierParticipant victim, eParticipationType partType)
        {
            FrontierParticipant activeParticipant = null;
            (int gained, int totalEffort) effortResult = (0, 0);
            switch (partType)
            {
                case eParticipationType.Player:
                    if (victim == null) return;
                    activeParticipant = killer;
                    int awardAmount = CalculateAwardFromParticipation(killer, partType, victim);
                    effortResult = killer.AddEffortAndIncrementKill(awardAmount, partType);
                    break;
                case eParticipationType.Lord:
                    activeParticipant = killer;
                    awardAmount = CalculateAwardFromParticipation(killer, partType);
                    effortResult = killer.AddEffortAndIncrementKill(awardAmount, partType);
                    break;
                case eParticipationType.Guard:
                    activeParticipant = killer;
                    awardAmount = CalculateAwardFromParticipation(killer, partType);
                    effortResult = killer.AddEffortAndIncrementKill(awardAmount, partType);
                    break;
                case eParticipationType.Mob:
                    activeParticipant = killer;
                    awardAmount = CalculateAwardFromParticipation(killer, partType);
                    effortResult = killer.AddEffortAndIncrementKill(awardAmount, partType);
                    break;
                case eParticipationType.PlayerDeath:
                    if (victim == null) return;
                    activeParticipant = victim;
                    awardAmount = CalculateAwardFromParticipation(killer, partType, victim);
                    effortResult = victim.AddEffortAndGetTotal(awardAmount);
                    break;
                case eParticipationType.GuardDeath:
                    if (victim == null) return;
                    activeParticipant = victim;
                    awardAmount = CalculateAwardFromParticipation(victim, partType);
                    effortResult = victim.AddEffortAndGetTotal(awardAmount);
                    break;
                case eParticipationType.WallRepair:
                    activeParticipant = killer;
                    awardAmount = CalculateAwardFromParticipation(killer, partType);
                    effortResult = killer.AddEffortAndGetTotal(awardAmount);
                    break;
            }
            if(activeParticipant == null) return;

            if (effortResult.gained > 0)
            {
                SendContributionUpdateMessage(activeParticipant, effortResult.gained, effortResult.totalEffort);
                
                if (activeParticipant.Participator is BTPlayer btPlayer && btPlayer.Settings != null)
                {
                    btPlayer.Settings.TotalEffort = effortResult.totalEffort;
                    btPlayer.Settings.LastBountyUpdate = DateTime.UtcNow;
                    btPlayer.Settings.Dirty = true;
                }
            }

        }

        private static void SendContributionUpdateMessage(FrontierParticipant frontierParticipant, int gained, int? totalEffort = null)
        {
            int currentEffort = totalEffort ?? frontierParticipant.TotalEffort;
            if (gained > 0)
            {
                frontierParticipant.Participator.Out.SendMessage(
                    $"Your war efforts have been rewarded with {gained} contribution points.\nYou now have a total of {currentEffort} contribution points.",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
            else if (gained == 0 && currentEffort >= 100)
            {
                frontierParticipant.Participator.Out.SendMessage(
                    "You are already at maximum contribution (100 points). Your efforts will be rewarded at the next interval.",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
            // If gained == 0 and not at max, don't send a message (shouldn't happen normally)
        }
        
        private static void AddPlayerParticipation(FrontierParticipant part, eParticipationType partType)
        {
            AddPlayerParticipation(part, null, partType);
        }

        private static int CalculateAwardFromParticipation(FrontierParticipant killer, eParticipationType type, FrontierParticipant victim = null)
        {
            //Doubling and halving happens first, then we calculate levelBonus and groupBonus off of the scaled value and add them all together for the final reward
            int value = 0;
            double valueScalar = 1.0;
            var groupDifference = null as int?;
            var levelBonus = 0;
            var groupBonus = 0;
            
            switch (type)
            {
                case eParticipationType.Player:
                    if(killer.Participator.Level < victim?.Participator.Level) valueScalar *= 2;
                    if(killer.Participator.Level < 35) valueScalar *= 0.5;
                    
                    value = (int)Math.Round(PLAYER_KILL_CONTRIBUTION * valueScalar);
                    
                    if(killer.Participator.Level < 50) levelBonus = Math.Min((int)(value * (50 - killer.Participator.Level) * 0.1), value); //bonus awards cap at 100% of base value
                    
                    groupDifference = (victim?.Participator.Group?.MemberCount ?? 1) - (killer.Participator.Group?.MemberCount ?? 1);
                    if(groupDifference is > 0) groupBonus = Math.Min((int)(value * (groupDifference * 0.2)), value);
                    
                    value += levelBonus + groupBonus;
                    break;
                case eParticipationType.Lord:
                    if(killer.Participator.Level < 35) valueScalar *= 0.5;
                    value = (int)Math.Round(LORD_KILL_CONTRIBUTION * valueScalar);
                    break;
                case eParticipationType.Guard:
                    break;
                case eParticipationType.Mob:
                    break;
                case eParticipationType.PlayerDeath:
                    if(victim == null) return 0;
                    if(victim.Participator.Level < killer.Participator.Level) valueScalar *= 2;
                    if(victim.Participator.Level < 35) valueScalar *= 0.5;

                    value = (int)Math.Round(DIE_TO_PLAYER_CONTRIBUTION * valueScalar);

                    if(victim.Participator.Level < 50) levelBonus = Math.Min((int)(value * (50 - victim.Participator.Level) * 0.1), value); // Low level victims get more bonus
                    
                    groupDifference = (killer.Participator.Group?.MemberCount ?? 1) - (victim.Participator.Group?.MemberCount ?? 1);
                    if(groupDifference is > 0) groupBonus = Math.Min((int)(value * (groupDifference * 0.2)), value);
                    
                    value += levelBonus + groupBonus;
                    break;
                case eParticipationType.GuardDeath:
                    break;
                case eParticipationType.WallRepair:
                    value = WALL_REPAIR_CONTRIBUTION;
                    break;
            }

            return Math.Max(0, value);
        }
        
        public static void PlayerKillsPlayer(BTPlayer killer, BTPlayer victim)
        {
            if (killer == null || victim == null) return;
            if (killer.CurrentRegionID == 249) return; // Don't count Darkness Falls
            AddPlayerParticipation(killer.FrontierParticipant, victim.FrontierParticipant, eParticipationType.Player);
        }
        
        public static void PlayerKillsGuard(BTPlayer killer)
        {
            if (killer == null) return;
            if (killer.CurrentRegionID == 249) return; // Don't count Darkness Falls
            AddPlayerParticipation(killer.FrontierParticipant, eParticipationType.Guard);
        }

        public static void PlayerKillsLord(BTPlayer killer)
        {
            if (killer == null) return;
            if (killer.CurrentRegionID == 249) return; // Don't count Darkness Falls
            AddPlayerParticipation(killer.FrontierParticipant, eParticipationType.Lord);
        }

        public static void PlayerKillsMob(BTPlayer killer)
        {
            if (killer == null) return;
            if (killer.CurrentRegionID == 249) return; // Don't count Darkness Falls
            AddPlayerParticipation(killer.FrontierParticipant, eParticipationType.Mob);
        }

        public static void DiesToPlayer(BTPlayer killer, BTPlayer victim)
        {
            if(killer == null || victim == null || killer.Realm == victim.Realm) return;
            if (victim.CurrentRegionID == 249) return; // Don't count Darkness Falls
            AddPlayerParticipation(killer.FrontierParticipant, victim.FrontierParticipant, eParticipationType.PlayerDeath);
        }

        public static void DiesToGuard(BTPlayer deadGuy)
        {
            if (deadGuy == null) return;
            if (deadGuy.CurrentRegionID == 249) return; // Don't count Darkness Falls
            AddPlayerParticipation(deadGuy.FrontierParticipant, eParticipationType.GuardDeath);
        }

        public static void PlayerRepairsWall(BTPlayer repairer)
        {
            if (repairer == null) return;
            if (repairer.CurrentRegionID == 249) return; // Don't count Darkness Falls
            AddPlayerParticipation(repairer.FrontierParticipant, eParticipationType.WallRepair);
        }

        /// <summary>
        /// Splits the capture contribution across the group that took the camp. A member shares it
        /// only from inside the camp's credit radius, the same test the realm standing award makes,
        /// so someone who stayed behind is not carried by the rest of their group.
        /// </summary>
        /// <summary>
        /// Contribution for supplies handed in at a keep or camp. Only supplies that may still earn
        /// delivery credit reach here (see <see cref="SupplyDeliveryCredit"/>); the withdrawal
        /// balance then offsets anything the player took back out of storage and still owes.
        /// </summary>
        public static int PlayerSuppliesKeep(BTPlayer supplier, int depositedAmount)
        {
            if (supplier == null) return 0;
            if (supplier.CurrentRegionID == 249) return 0; // Don't count Darkness Falls
            if (depositedAmount <= 0) return 0;

            int amount = supplier.FrontierParticipant.RecordKeepSupplyDeposit(depositedAmount);
            if (amount <= 0) return 0;

            var effortResult = supplier.FrontierParticipant.AddEffortAndGetTotal(amount);
            if (effortResult.gained > 0)
            {
                SendContributionUpdateMessage(supplier.FrontierParticipant, effortResult.gained, effortResult.totalEffort);
                if (supplier.Settings != null)
                {
                    supplier.Settings.TotalEffort = effortResult.totalEffort;
                    supplier.Settings.LastBountyUpdate = DateTime.UtcNow;
                    supplier.Settings.Dirty = true;
                }
            }

            return amount;
        }

        public static void PlayerCapturesSupplyCamp(BTPlayer capturer, GameSupplyCamp camp)
        {
            if (capturer == null || camp == null) return;
            if (capturer.CurrentRegionID == 249) return; // Don't count Darkness Falls

            int totalAmount = Properties.SUPPLY_CAMP_CAPTURE_PARTICIPATION;
            if (totalAmount <= 0) return;

            // The capturer is standing on the camp, so they never depend on the radius test.
            List<BTPlayer> recipients = new List<BTPlayer> { capturer };
            if (capturer.Group != null)
            {
                foreach (GamePlayer member in capturer.Group.GetMembersInTheGroup())
                {
                    if (member == capturer || member is not BTPlayer btMember)
                        continue;

                    if (!btMember.IsAlive || btMember.ObjectState != GameObject.eObjectState.Active)
                        continue;

                    if (btMember.CurrentRegionID != camp.CurrentRegionID
                        || !btMember.IsWithinRadius(camp, GameSupplyCamp.CAPTURE_CREDIT_RADIUS))
                    {
                        continue;
                    }

                    recipients.Add(btMember);
                }
            }

            if (recipients.Count == 0) return;

            // Divide contribution among group members, rounding up
            int amountPerPlayer = (int)Math.Ceiling((double)totalAmount / recipients.Count);

            foreach (BTPlayer recipient in recipients)
            {
                var effortResult = recipient.FrontierParticipant.AddEffortAndGetTotal(amountPerPlayer);

                if (effortResult.gained > 0)
                {
                    SendContributionUpdateMessage(recipient.FrontierParticipant, effortResult.gained, effortResult.totalEffort);

                    if (recipient.Settings != null)
                    {
                        recipient.Settings.TotalEffort = effortResult.totalEffort;
                        recipient.Settings.LastBountyUpdate = DateTime.UtcNow;
                        recipient.Settings.Dirty = true;
                    }
                }
            }
        }

        public static void PlayerCapturesScoutingPost(BTPlayer capturer)
        {
            if (capturer == null) return;
            if (capturer.CurrentRegionID == 249) return; // Don't count Darkness Falls

            int totalAmount = Properties.SCOUTING_POST_CAPTURE_PARTICIPATION;
            if (totalAmount <= 0) return;

            // Get all group members or just the capturer if solo
            List<BTPlayer> recipients = new List<BTPlayer>();
            if (capturer.Group != null)
            {
                foreach (GamePlayer member in capturer.Group.GetMembersInTheGroup())
                {
                    if (member is BTPlayer btMember && btMember.IsAlive && btMember.ObjectState == GameObject.eObjectState.Active)
                    {
                        recipients.Add(btMember);
                    }
                }
            }
            else
            {
                recipients.Add(capturer);
            }

            if (recipients.Count == 0) return;

            // Divide contribution among group members, rounding up
            int amountPerPlayer = (int)Math.Ceiling((double)totalAmount / recipients.Count);

            foreach (BTPlayer recipient in recipients)
            {
                var effortResult = recipient.FrontierParticipant.AddEffortAndGetTotal(amountPerPlayer);

                if (effortResult.gained > 0)
                {
                    SendContributionUpdateMessage(recipient.FrontierParticipant, effortResult.gained, effortResult.totalEffort);

                    if (recipient.Settings != null)
                    {
                        recipient.Settings.TotalEffort = effortResult.totalEffort;
                        recipient.Settings.LastBountyUpdate = DateTime.UtcNow;
                        recipient.Settings.Dirty = true;
                    }
                }
            }
        }

        public static void PlayerRefreshesScoutingPost(BTPlayer refresher, double scalingFactor)
        {
            if (refresher == null) return;
            if (refresher.CurrentRegionID == 249) return; // Don't count Darkness Falls

            int baseAmount = Properties.SCOUTING_POST_CAPTURE_PARTICIPATION;
            if (baseAmount <= 0) return;

            // Scale the reward based on time remaining (e.g., 10 min out of 15 = 0.666 scaling)
            int totalAmount = (int)Math.Ceiling(baseAmount * scalingFactor);
            if (totalAmount <= 0) return;

            // Get all group members or just the refresher if solo
            List<BTPlayer> recipients = new List<BTPlayer>();
            if (refresher.Group != null)
            {
                foreach (GamePlayer member in refresher.Group.GetMembersInTheGroup())
                {
                    if (member is BTPlayer btMember && btMember.IsAlive && btMember.ObjectState == GameObject.eObjectState.Active)
                    {
                        recipients.Add(btMember);
                    }
                }
            }
            else
            {
                recipients.Add(refresher);
            }

            if (recipients.Count == 0) return;

            // Divide contribution among group members, rounding up
            int amountPerPlayer = (int)Math.Ceiling((double)totalAmount / recipients.Count);

            foreach (BTPlayer recipient in recipients)
            {
                var effortResult = recipient.FrontierParticipant.AddEffortAndGetTotal(amountPerPlayer);

                if (effortResult.gained > 0)
                {
                    SendContributionUpdateMessage(recipient.FrontierParticipant, effortResult.gained, effortResult.totalEffort);

                    if (recipient.Settings != null)
                    {
                        recipient.Settings.TotalEffort = effortResult.totalEffort;
                        recipient.Settings.LastBountyUpdate = DateTime.UtcNow;
                        recipient.Settings.Dirty = true;
                    }
                }
            }
        }

        public static void PlayerBountyCashIn(BTPlayer player, long amount)
        {
            if (player == null || amount < 1) return;
            var gained = (int)(amount * 0.1);
            var effortResult = player.FrontierParticipant.AddEffortAndGetTotal(gained);
            SendContributionUpdateMessage(player.FrontierParticipant, effortResult.gained, effortResult.totalEffort);

            if (player.Settings != null)
            {
                var snapshot = player.FrontierParticipant.GetPersistenceSnapshot();
                player.Settings.PersonalBountyPool = snapshot.personalBountyPool;
                player.Settings.StealableBountyPool = snapshot.stealableBountyPool;
                player.Settings.TotalEffort = snapshot.totalEffort;
                player.Settings.LastBountyUpdate = DateTime.UtcNow;
                player.Settings.Dirty = true;
            }
        }

        public static void AwardContenderCycleParticipation(GamePlayer player, int amount)
        {
            if (player == null || amount < 1) return;

            BTPlayer btPlayer = player as BTPlayer;
            if (btPlayer?.FrontierParticipant == null) return;

            // Ensure minimum participation - only increase if the new amount is higher
            var effortResult = btPlayer.FrontierParticipant.RaiseTotalEffortAtLeast(amount);

            if (btPlayer.Settings != null)
            {
                btPlayer.Settings.TotalEffort = effortResult.totalEffort;
                btPlayer.Settings.LastBountyUpdate = DateTime.UtcNow;
                btPlayer.Settings.Dirty = true;
            }

            string participationTier = effortResult.totalEffort >= 100 ? "maximum" : "high";
            string changeInfo = effortResult.totalEffort > effortResult.previousEffort
                ? $"increased to {effortResult.totalEffort}"
                : $"already at {effortResult.previousEffort}";

            btPlayer.Out.SendMessage(
                $"Your hunt efforts have earned {participationTier} frontier participation ({changeInfo} points)!",
                eChatType.CT_Important,
                eChatLoc.CL_SystemWindow);

            log.Info($"[FRONTIER-PARTICIPATION] Contender cycle participation for {btPlayer.Name}: {effortResult.previousEffort} -> {effortResult.totalEffort} points (requested: {amount})");
        }

        public static void AwardTaskmasterParticipation(GamePlayer player, int amount, string messageContext = "taskmaster efforts")
        {
            AwardExtraContribution(player, amount, messageContext);
        }

        /// <summary>
        /// Adds contribution earned outside the participation table, such as the Siege Master realm
        /// standing bonus paying for a repair the repair itself has already been credited for.
        /// </summary>
        public static void AwardExtraContribution(GamePlayer player, int amount, string messageContext)
        {
            if (player == null || amount < 1) return;

            BTPlayer btPlayer = player as BTPlayer;
            if (btPlayer?.FrontierParticipant == null) return;

            var effortResult = btPlayer.FrontierParticipant.AddEffortAndGetTotal(amount);

            if (btPlayer.Settings != null)
            {
                btPlayer.Settings.TotalEffort = effortResult.totalEffort;
                btPlayer.Settings.LastBountyUpdate = DateTime.UtcNow;
                btPlayer.Settings.Dirty = true;
            }

            if (effortResult.gained > 0)
            {
                btPlayer.Out.SendMessage(
                    $"Your {messageContext} have granted you {effortResult.gained} contribution points.\nYou now have a total of {effortResult.totalEffort} contribution points.",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
            }
            else if (effortResult.totalEffort >= 100)
            {
                btPlayer.Out.SendMessage(
                    "You are already at maximum contribution (100 points). Your efforts will be rewarded at the next interval.",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
            }

            log.Info($"[FRONTIER-PARTICIPATION] {messageContext} for {btPlayer.Name}: gained {effortResult.gained} points (requested: {amount}), total: {effortResult.totalEffort}");
        }
    }
    
    public class FrontierParticipant
    {
        private readonly Lock _bountyLock = new();

        public GamePlayer Participator { get; private set; }

        private int _playerKills;
        private int _lordKills;
        private int _guardKills;
        private int _mobKills;
        private int _totalEffort;
        private int _keepSupplyWithdrawalBalance;
        private long _personalBountyPool;
        private long _stealableBountyPool;

        public int PlayerKills
        {
            get { return Volatile.Read(ref _playerKills); }
        }

        public int LordKills
        {
            get { return Volatile.Read(ref _lordKills); }
        }

        public int GuardKills
        {
            get { return Volatile.Read(ref _guardKills); }
        }

        public int MobKills
        {
            get { return Volatile.Read(ref _mobKills); }
        }

        public int TotalEffort
        {
            get { return Volatile.Read(ref _totalEffort); }
        }

        public long PersonalBountyPool
        {
            get
            {
                lock (_bountyLock)
                {
                    return _personalBountyPool;
                }
            }
        }

        public long StealableBountyPool
        {
            get
            {
                lock (_bountyLock)
                {
                    return _stealableBountyPool;
                }
            }
        }

        public FrontierParticipant(GamePlayer participant)
        {
            Participator = participant;
        }

        public void UpdateParticipator(GamePlayer newParticipator)
        {
            Participator = newParticipator;
        }

        public void IncrementKill(eParticipationType type)
        {
            switch (type)
            {
                case eParticipationType.Player: Interlocked.Increment(ref _playerKills); break;
                case eParticipationType.Lord: Interlocked.Increment(ref _lordKills); break;
                case eParticipationType.Guard: Interlocked.Increment(ref _guardKills); break;
                case eParticipationType.Mob: Interlocked.Increment(ref _mobKills); break;
            }
        }

        public void AddEffort(int amount)
        {
            AddEffortAndGetTotal(amount);
        }

        public (int gained, int totalEffort) AddEffortAndIncrementKill(int amount, eParticipationType type)
        {
            var result = AddEffortAndGetTotal(amount);
            IncrementKill(type);
            return result;
        }

        public int KeepSupplyWithdrawalBalance
        {
            get { return Volatile.Read(ref _keepSupplyWithdrawalBalance); }
        }

        public void RecordKeepSupplyWithdrawal(int amount)
        {
            if (amount <= 0)
                return;

            Interlocked.Add(ref _keepSupplyWithdrawalBalance, amount);
        }

        /// <summary>Withdrawn supplies that were put back or spent, which settles that much of the balance.</summary>
        public void SettleKeepSupplyWithdrawal(int amount)
        {
            if (amount <= 0)
                return;

            while (true)
            {
                int balance = Volatile.Read(ref _keepSupplyWithdrawalBalance);
                int updated = Math.Max(0, balance - amount);

                if (Interlocked.CompareExchange(ref _keepSupplyWithdrawalBalance, updated, balance) == balance)
                    return;
            }
        }

        public int RecordKeepSupplyDeposit(int amount)
        {
            if (amount <= 0)
                return 0;

            while (true)
            {
                int balance = Volatile.Read(ref _keepSupplyWithdrawalBalance);
                int amountOffsetByWithdrawals = Math.Min(amount, balance);
                int updatedBalance = balance - amountOffsetByWithdrawals;

                if (Interlocked.CompareExchange(ref _keepSupplyWithdrawalBalance, updatedBalance, balance) == balance)
                    return amount - amountOffsetByWithdrawals;
            }
        }

        public int AddEffortAndGetGained(int amount)
        {
            return AddEffortAndGetTotal(amount).gained;
        }

        public (int gained, int totalEffort) AddEffortAndGetTotal(int amount)
        {
            while (true)
            {
                int before = Volatile.Read(ref _totalEffort);
                int after = Math.Min(before + amount, 100);

                if (Interlocked.CompareExchange(ref _totalEffort, after, before) == before)
                    return (after - before, after);
            }
        }

        public void ApplyDecay(bool notInRvR)
        {
            while (true)
            {
                int current = Volatile.Read(ref _totalEffort);
                int decayed = current == 100 ? current + 50 : current; // Bonus for max participation
                decayed = notInRvR ? decayed / 4 : decayed / 2;
                if (decayed < 3) decayed = 0;

                if (Interlocked.CompareExchange(ref _totalEffort, decayed, current) == current)
                    return;
            }
        }

        public void ResetParticipation()
        {
            Interlocked.Exchange(ref _totalEffort, 0);
            ResetKills();
        }

        public void ResetKills()
        {
            Interlocked.Exchange(ref _playerKills, 0);
            Interlocked.Exchange(ref _lordKills, 0);
            Interlocked.Exchange(ref _guardKills, 0);
            Interlocked.Exchange(ref _mobKills, 0);
        }

        public (long personal, long stealable) ResetBountyPool()
        {
            (long personal, long stealable) snapshot;
            lock (_bountyLock)
            {
                _personalBountyPool = 0;
                _stealableBountyPool = 0;
                snapshot = (_personalBountyPool, _stealableBountyPool);
            }

            if (Participator is BTPlayer btPlayer && btPlayer.Settings != null)
            {
                btPlayer.Settings.PersonalBountyPool = snapshot.personal;
                btPlayer.Settings.StealableBountyPool = snapshot.stealable;
                btPlayer.Settings.LastBountyUpdate = DateTime.UtcNow;
                btPlayer.Settings.Dirty = true;
            }

            return snapshot;
        }

        public (long personal, long stealable) SetBountyPools(long personalPool, long stealablePool)
        {
            lock (_bountyLock)
            {
                _personalBountyPool = personalPool;
                _stealableBountyPool = stealablePool;
                return (_personalBountyPool, _stealableBountyPool);
            }
        }

        public void SetTotalEffort(int effort)
        {
            Interlocked.Exchange(ref _totalEffort, effort);
        }

        public (int previousEffort, int totalEffort) RaiseTotalEffortAtLeast(int effort)
        {
            while (true)
            {
                int current = Volatile.Read(ref _totalEffort);
                if (current >= effort)
                    return (current, current);

                if (Interlocked.CompareExchange(ref _totalEffort, effort, current) == current)
                    return (current, effort);
            }
        }

        public (long personal, long stealable) AddToBountyPools(long amount)
        {
            lock (_bountyLock)
            {
                _personalBountyPool += amount;
                _stealableBountyPool += amount;
                return (_personalBountyPool, _stealableBountyPool);
            }
        }

        public long SubtractFromStealableBounty(long amount)
        {
            lock (_bountyLock)
            {
                _stealableBountyPool = Math.Max(0, _stealableBountyPool - amount);
                return _stealableBountyPool;
            }
        }

        public long ClearStealableBounty()
        {
            lock (_bountyLock)
            {
                _stealableBountyPool = 0;
                return _stealableBountyPool;
            }
        }

        public bool TryGetPersonalBountyPool(out long personalPool)
        {
            lock (_bountyLock)
            {
                personalPool = _personalBountyPool;
                return personalPool > 0;
            }
        }

        public bool TryTakeHalfStealableBounty(out long stolenBountyDividend, out long remainingStealableBounty)
        {
            lock (_bountyLock)
            {
                stolenBountyDividend = 0;
                remainingStealableBounty = _stealableBountyPool;

                if (_stealableBountyPool <= 0)
                    return false;

                stolenBountyDividend = _stealableBountyPool / 2;
                _stealableBountyPool = Math.Max(0, _stealableBountyPool - stolenBountyDividend);
                remainingStealableBounty = _stealableBountyPool;
                return true;
            }
        }

        public (long personal, long stealable) GetBountyPools()
        {
            lock (_bountyLock)
            {
                return (_personalBountyPool, _stealableBountyPool);
            }
        }

        public (long personalBountyPool, long stealableBountyPool, int totalEffort) GetPersistenceSnapshot()
        {
            lock (_bountyLock)
            {
                return (_personalBountyPool, _stealableBountyPool, Volatile.Read(ref _totalEffort));
            }
        }

        public (int effort, int playerKills, int lordKills, int guardKills, int mobKills) GetAllStats()
        {
            return (
                Volatile.Read(ref _totalEffort),
                Volatile.Read(ref _playerKills),
                Volatile.Read(ref _lordKills),
                Volatile.Read(ref _guardKills),
                Volatile.Read(ref _mobKills));
        }
    }
}
