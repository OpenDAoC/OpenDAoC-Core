using System;
using System.Collections.Generic;
using System.Linq;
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
        private const int KEEP_SUPPLY_CONTRIBUTION = 5;

        private static long AWARD_INTERVAL = Properties.FRONTIER_PARTICIPATION_AWARD_INTERVAL * 60000;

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

        private static bool ProcessAward(FrontierParticipant part)
        {
            GamePlayer participant = part.Participator;
            if (participant == null || part.TotalEffort < 1) return false;

            //recalculate XP to be equal to 5 yellow mob kills
            var baseXP = (int)Math.Round((participant.ExperienceForNextLevel - participant.ExperienceForCurrentLevel) * 0.05 * (1 - participant.Level/100.0));
            var baseRP = Properties.FRONTIER_PARTICIPATION_RP_REWARD;
            var baseGold = Properties.FRONTIER_PARTICIPATION_GOLD_REWARD;
            var baseBPs = Properties.FRONTIER_PARTICIPATION_BP_REWARD;

            var awardScalar = part.TotalEffort switch
            {
                >= 90 => 1.0,
                >= 75 => 0.8 + 0.2 * (part.TotalEffort - 75) / 15,
                >= 50 => 0.65 + 0.15 * (part.TotalEffort - 50) / 25,
                >= 35 => 0.4 + 0.25 * (part.TotalEffort - 35) / 15,
                >= 10 => 0.1 + 0.1 * (part.TotalEffort - 10) / 25,
                _ => 0
            };

            var realmLevelModifiedRP = participant.RealmLevel switch
            {
                >= 70 => 1,
                <= 35 => baseRP,
                _ => (int)(baseRP * Math.Exp(-0.13 * (participant.RealmLevel - 35)))
            };

            var awardXP = (int)Math.Round(baseXP * awardScalar);
            var awardRP = (int)Math.Round(realmLevelModifiedRP * awardScalar);
            var awardGold = (int)Math.Round(baseGold * awardScalar);
            var awardBPs = (int)Math.Round(baseBPs * awardScalar);

            if(awardXP > 0) participant.GainExperience(eXPSource.Task, awardXP, false);
            if(awardRP > 0) participant.GainRealmPoints(awardRP, false);
            if(awardGold > 0) participant.AddMoney(EMoneySource.Participation, Money.GetMoney(0,0,awardGold,Util.Random(99),Util.Random(99)));
            if(awardBPs > 0) participant.GainBountyPoints(awardBPs, false);

            bool anyReward = awardXP > 0 || awardRP > 0 || awardGold > 0 || awardBPs > 0;

            // If player had contribution but received no rewards, provide debug information
            if (!anyReward && part.TotalEffort >= 10)
            {
                participant.Out.SendMessage(
                    $"[BUG] Frontier participation awarded 0 rewards despite {part.TotalEffort} contribution.\n" +
                    $"Please report this bug with the following details:\n" +
                    $"  Level: {participant.Level} | Realm Level: {participant.RealmLevel}\n" +
                    $"  Contribution: {part.TotalEffort} | Effectiveness: {awardScalar * 100:F1}%\n" +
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
            int before = 0;
            FrontierParticipant activeParticipant = null;
            switch (partType)
            {
                case eParticipationType.Player:
                    if (victim == null) return;
                    activeParticipant = killer;
                    int awardAmount = CalculateAwardFromParticipation(killer, partType, victim);
                    before = killer.TotalEffort;
                    killer.AddEffort(awardAmount);
                    killer.IncrementKill(partType);
                    break;
                case eParticipationType.Lord:
                    activeParticipant = killer;
                    awardAmount = CalculateAwardFromParticipation(killer, partType);
                    before = killer.TotalEffort;
                    killer.AddEffort(awardAmount);
                    killer.IncrementKill(partType);
                    break;
                case eParticipationType.Guard:
                    activeParticipant = killer;
                    awardAmount = CalculateAwardFromParticipation(killer, partType);
                    before = killer.TotalEffort;
                    killer.AddEffort(awardAmount);
                    killer.IncrementKill(partType);
                    break;
                case eParticipationType.Mob:
                    activeParticipant = killer;
                    awardAmount = CalculateAwardFromParticipation(killer, partType);
                    before = killer.TotalEffort;
                    killer.AddEffort(awardAmount);
                    killer.IncrementKill(partType);
                    break;
                case eParticipationType.PlayerDeath:
                    if (victim == null) return;
                    activeParticipant = victim;
                    awardAmount = CalculateAwardFromParticipation(killer, partType, victim);
                    before = victim.TotalEffort;
                    victim.AddEffort(awardAmount);
                    break;
                case eParticipationType.GuardDeath:
                    if (victim == null) return;
                    activeParticipant = victim;
                    awardAmount = CalculateAwardFromParticipation(victim, partType);
                    before = victim.TotalEffort;
                    victim.AddEffort(awardAmount);
                    break;
                case eParticipationType.WallRepair:
                    activeParticipant = killer;
                    awardAmount = CalculateAwardFromParticipation(killer, partType);
                    before = killer.TotalEffort;
                    killer.AddEffort(awardAmount);
                    break;
                case eParticipationType.KeepSupply:
                    activeParticipant = killer;
                    awardAmount = CalculateAwardFromParticipation(killer, partType);
                    before = killer.TotalEffort;
                    killer.AddEffort(awardAmount);
                    break;
            }
            if(activeParticipant == null) return;

            int gained = activeParticipant.TotalEffort - before;
            if (gained > 0)
            {
                SendContributionUpdateMessage(activeParticipant, gained);
                
                if (activeParticipant.Participator is BTPlayer btPlayer && btPlayer.Settings != null)
                {
                    btPlayer.Settings.TotalEffort = activeParticipant.TotalEffort;
                    btPlayer.Settings.LastBountyUpdate = DateTime.UtcNow;
                    btPlayer.Settings.Dirty = true;
                }
            }

        }

        private static void SendContributionUpdateMessage(FrontierParticipant frontierParticipant, int gained)
        {
            if (gained > 0)
            {
                frontierParticipant.Participator.Out.SendMessage(
                    $"Your war efforts have been rewarded with {gained} contribution points.\nYou now have a total of {frontierParticipant.TotalEffort} contribution points.",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
            else if (gained == 0 && frontierParticipant.TotalEffort >= 100)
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
                case eParticipationType.KeepSupply:
                    value = KEEP_SUPPLY_CONTRIBUTION;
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

        public static void PlayerSuppliesKeep(BTPlayer supplier)
        {
            if (supplier == null) return;
            if (supplier.CurrentRegionID == 249) return; // Don't count Darkness Falls
            AddPlayerParticipation(supplier.FrontierParticipant, eParticipationType.KeepSupply);
        }

        public static void PlayerCapturesSupplyCamp(BTPlayer capturer)
        {
            if (capturer == null) return;
            if (capturer.CurrentRegionID == 249) return; // Don't count Darkness Falls

            int totalAmount = Properties.SUPPLY_CAMP_CAPTURE_PARTICIPATION;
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
                int before = recipient.FrontierParticipant.TotalEffort;
                recipient.FrontierParticipant.AddEffort(amountPerPlayer);
                int gained = recipient.FrontierParticipant.TotalEffort - before;

                if (gained > 0)
                {
                    SendContributionUpdateMessage(recipient.FrontierParticipant, gained);

                    if (recipient.Settings != null)
                    {
                        recipient.Settings.TotalEffort = recipient.FrontierParticipant.TotalEffort;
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
                int before = recipient.FrontierParticipant.TotalEffort;
                recipient.FrontierParticipant.AddEffort(amountPerPlayer);
                int gained = recipient.FrontierParticipant.TotalEffort - before;

                if (gained > 0)
                {
                    SendContributionUpdateMessage(recipient.FrontierParticipant, gained);

                    if (recipient.Settings != null)
                    {
                        recipient.Settings.TotalEffort = recipient.FrontierParticipant.TotalEffort;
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
                int before = recipient.FrontierParticipant.TotalEffort;
                recipient.FrontierParticipant.AddEffort(amountPerPlayer);
                int gained = recipient.FrontierParticipant.TotalEffort - before;

                if (gained > 0)
                {
                    SendContributionUpdateMessage(recipient.FrontierParticipant, gained);

                    if (recipient.Settings != null)
                    {
                        recipient.Settings.TotalEffort = recipient.FrontierParticipant.TotalEffort;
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
            var actualGained = player.FrontierParticipant.AddEffortAndGetGained(gained);
            SendContributionUpdateMessage(player.FrontierParticipant, actualGained);

            if (player.Settings != null)
            {
                player.Settings.PersonalBountyPool = player.FrontierParticipant.PersonalBountyPool;
                player.Settings.StealableBountyPool = player.FrontierParticipant.StealableBountyPool;
                player.Settings.TotalEffort = player.FrontierParticipant.TotalEffort;
                player.Settings.LastBountyUpdate = DateTime.UtcNow;
                player.Settings.Dirty = true;
            }
        }

        public static void AwardPredatorCycleParticipation(GamePlayer player, int amount)
        {
            if (player == null || amount < 1) return;

            BTPlayer btPlayer = player as BTPlayer;
            if (btPlayer?.FrontierParticipant == null) return;

            // Ensure minimum participation - only increase if the new amount is higher
            int currentEffort = btPlayer.FrontierParticipant.TotalEffort;
            int newEffort = Math.Max(currentEffort, amount);

            btPlayer.FrontierParticipant.SetTotalEffort(newEffort);

            if (btPlayer.Settings != null)
            {
                btPlayer.Settings.TotalEffort = newEffort;
                btPlayer.Settings.LastBountyUpdate = DateTime.UtcNow;
                btPlayer.Settings.Dirty = true;
            }

            string participationTier = newEffort >= 100 ? "maximum" : "high";
            string changeInfo = newEffort > currentEffort
                ? $"increased to {newEffort}"
                : $"already at {currentEffort}";

            btPlayer.Out.SendMessage(
                $"Your hunt efforts have earned {participationTier} frontier participation ({changeInfo} points)!",
                eChatType.CT_Important,
                eChatLoc.CL_SystemWindow);

            log.Info($"[FRONTIER-PARTICIPATION] Predator cycle participation for {btPlayer.Name}: {currentEffort} -> {newEffort} points (requested: {amount})");
        }

        public static void AwardTaskmasterParticipation(GamePlayer player, int amount, string messageContext = "taskmaster efforts")
        {
            if (player == null || amount < 1) return;

            BTPlayer btPlayer = player as BTPlayer;
            if (btPlayer?.FrontierParticipant == null) return;

            int actualGained = btPlayer.FrontierParticipant.AddEffortAndGetGained(amount);

            if (btPlayer.Settings != null)
            {
                btPlayer.Settings.TotalEffort = btPlayer.FrontierParticipant.TotalEffort;
                btPlayer.Settings.LastBountyUpdate = DateTime.UtcNow;
                btPlayer.Settings.Dirty = true;
            }

            if (actualGained > 0)
            {
                btPlayer.Out.SendMessage(
                    $"Your {messageContext} have granted you {actualGained} contribution points.\nYou now have a total of {btPlayer.FrontierParticipant.TotalEffort} contribution points.",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
            }
            else if (btPlayer.FrontierParticipant.TotalEffort >= 100)
            {
                btPlayer.Out.SendMessage(
                    "You are already at maximum contribution (100 points). Your efforts will be rewarded at the next interval.",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
            }

            log.Info($"[FRONTIER-PARTICIPATION] Taskmaster participation for {btPlayer.Name}: gained {actualGained} points (requested: {amount}), total: {btPlayer.FrontierParticipant.TotalEffort}");
        }
    }
    
    public class FrontierParticipant
    {
        private readonly object _lock = new object();

        public GamePlayer Participator { get; private set; }

        private int _playerKills;
        private int _lordKills;
        private int _guardKills;
        private int _mobKills;
        private int _totalEffort;
        private int _keepSupplyWithdrawalBalance;
        private long _personalBountyPool;
        private long _stealableBountyPool;

        // Thread-safe properties with consistent locking
        public int PlayerKills
        {
            get { lock (_lock) return _playerKills; }
        }

        public int LordKills
        {
            get { lock (_lock) return _lordKills; }
        }

        public int GuardKills
        {
            get { lock (_lock) return _guardKills; }
        }

        public int MobKills
        {
            get { lock (_lock) return _mobKills; }
        }

        public int TotalEffort
        {
            get { lock (_lock) return _totalEffort; }
        }

        public int KeepSupplyWithdrawalBalance
        {
            get { lock (_lock) return _keepSupplyWithdrawalBalance; }
        }

        public long PersonalBountyPool
        {
            get { lock (_lock) return _personalBountyPool; }
        }

        public long StealableBountyPool
        {
            get { lock (_lock) return _stealableBountyPool; }
        }

        public FrontierParticipant(GamePlayer participant)
        {
            Participator = participant;
        }

        public void UpdateParticipator(GamePlayer newParticipator)
        {
            Participator = newParticipator;
        }

        // Thread-safe operations
        public void IncrementKill(eParticipationType type)
        {
            lock (_lock)
            {
                switch (type)
                {
                    case eParticipationType.Player: _playerKills++; break;
                    case eParticipationType.Lord: _lordKills++; break;
                    case eParticipationType.Guard: _guardKills++; break;
                    case eParticipationType.Mob: _mobKills++; break;
                }
            }
        }

        public void AddEffort(int amount)
        {
            lock (_lock)
            {
                _totalEffort = Math.Min(_totalEffort + amount, 100);
            }
        }

        public void RecordKeepSupplyWithdrawal(int amount)
        {
            lock (_lock)
            {
                if (amount <= 0)
                    return;

                _keepSupplyWithdrawalBalance += amount;
            }
        }

        public int RecordKeepSupplyDeposit(int amount)
        {
            lock (_lock)
            {
                if (amount <= 0)
                    return 0;

                int amountOffsetByWithdrawals = Math.Min(amount, _keepSupplyWithdrawalBalance);
                _keepSupplyWithdrawalBalance -= amountOffsetByWithdrawals;

                return amount - amountOffsetByWithdrawals;
            }
        }

        public int AddEffortAndGetGained(int amount)
        {
            lock (_lock)
            {
                int before = _totalEffort;
                _totalEffort = Math.Min(_totalEffort + amount, 100);
                return _totalEffort - before;
            }
        }

        public void ApplyDecay(bool notInRvR)
        {
            lock (_lock)
            {
                if (_totalEffort == 100) _totalEffort += 50; // Bonus for max participation
                _totalEffort = notInRvR ? _totalEffort / 4 : _totalEffort / 2;
                if (_totalEffort < 3) _totalEffort = 0;
            }
        }

        public void ResetParticipation()
        {
            lock (_lock)
            {
                _totalEffort = 0;
                _playerKills = 0;
                _lordKills = 0;
                _guardKills = 0;
                _mobKills = 0;
            }
        }

        public void ResetKills()
        {
            lock (_lock)
            {
                _playerKills = 0;
                _lordKills = 0;
                _guardKills = 0;
                _mobKills = 0;
            }
        }

        public void ResetBountyPool()
        {
            lock (_lock)
            {
                _personalBountyPool = 0;
                _stealableBountyPool = 0;
            }

            if (Participator is BTPlayer btPlayer && btPlayer.Settings != null)
            {
                btPlayer.Settings.PersonalBountyPool = 0;
                btPlayer.Settings.StealableBountyPool = 0;
                btPlayer.Settings.LastBountyUpdate = DateTime.UtcNow;
                btPlayer.Settings.Dirty = true;
            }
        }

        public void SetBountyPools(long personalPool, long stealablePool)
        {
            lock (_lock)
            {
                _personalBountyPool = personalPool;
                _stealableBountyPool = stealablePool;
            }
        }

        public void SetTotalEffort(int effort)
        {
            lock (_lock)
            {
                _totalEffort = effort;
            }
        }

        public void AddToBountyPools(long amount)
        {
            lock (_lock)
            {
                _personalBountyPool += amount;
                _stealableBountyPool += amount;
            }
        }

        public void SubtractFromStealableBounty(long amount)
        {
            lock (_lock)
            {
                _stealableBountyPool = Math.Max(0, _stealableBountyPool - amount);
            }
        }

        public void ClearStealableBounty()
        {
            lock (_lock)
            {
                _stealableBountyPool = 0;
            }
        }

        // Compound atomic reads for consistent snapshots
        public (long personal, long stealable) GetBountyPools()
        {
            lock (_lock)
            {
                return (_personalBountyPool, _stealableBountyPool);
            }
        }

        public (int effort, int playerKills, int lordKills, int guardKills, int mobKills) GetAllStats()
        {
            lock (_lock)
            {
                return (_totalEffort, _playerKills, _lordKills, _guardKills, _mobKills);
            }
        }
    }
}
