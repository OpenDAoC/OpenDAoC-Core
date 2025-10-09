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
        private const int LORD_KILL_CONTRIBUTION = 50;
        private const int DIE_TO_PLAYER_CONTRIBUTION = 15;
        private const int WALL_REPAIR_CONTRIBUTION = 5;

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
                    .Where(a => a is BTPlayer {FrontierParticipant.TotalEffort: > 0})
                    .Select(a => a as BTPlayer)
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
            var awardXP = (int)Math.Round((participant.ExperienceForNextLevel - participant.ExperienceForCurrentLevel) * 0.05 * (1 - participant.Level/100.0));
            var awardRP = Properties.FRONTIER_PARTICIPATION_RP_REWARD;
            var awardGold = Properties.FRONTIER_PARTICIPATION_GOLD_REWARD;
            var awardBPs = Properties.FRONTIER_PARTICIPATION_BP_REWARD;
            
            var awardScalar = part.TotalEffort switch
            {
                >= 90 => 1.0,
                >= 75 => 0.8 + 0.2 * (part.TotalEffort - 75) / 15,
                >= 50 => 0.65 + 0.15 * (part.TotalEffort - 50) / 25,
                >= 35 => 0.4 + 0.25 * (part.TotalEffort - 35) / 15,
                >= 10 => 0.1 + 0.1 * (part.TotalEffort - 10) / 25,
                _ => 0
            };

            awardRP = participant.RealmLevel switch
            {
                >= 70 => 1,
                <= 35 => awardRP,
                _ => (int)(awardRP * Math.Exp(-0.13 * (participant.RealmLevel - 35)))
            };
            
            awardXP = (int)Math.Round(awardXP * awardScalar);
            awardRP = (int)Math.Round(awardRP * awardScalar);
            awardGold = (int)Math.Round(awardGold * awardScalar);
            awardBPs = (int)Math.Round(awardBPs * awardScalar);
            
            if(awardXP > 0) participant.GainExperience(eXPSource.Task, awardXP, false);
            if(awardRP > 0) participant.GainRealmPoints(awardRP, false);
            if(awardGold > 0) participant.AddMoney(EMoneySource.Participation, Money.GetMoney(0,0,awardGold,Util.Random(99),Util.Random(99)));
            if(awardBPs > 0) participant.GainBountyPoints(awardBPs, false);


            return awardXP > 0 || awardRP > 0 || awardGold > 0 || awardBPs > 0;
        }
        
        private static void DecayParticipation(FrontierParticipant part)
        {
            if (part.TotalEffort == 100) part.TotalEffort += 50; //add bonus award for being max participation
            if (part.Participator != null && !part.Participator.CurrentZone.IsRvR)
            {
                part.TotalEffort /= 4;
            }
            else
            {
                part.TotalEffort /= 2;
            }
            if (part.TotalEffort < 3)
            {
                part.TotalEffort = 0;
            }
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
                    before = killer.TotalEffort;
                    killer.TotalEffort += CalculateAwardFromParticipation(killer, partType, victim);
                    activeParticipant = killer;
                    killer.PlayerKills++;
                    break;
                case eParticipationType.Lord:
                    before = killer.TotalEffort;
                    killer.TotalEffort += CalculateAwardFromParticipation(killer, partType);
                    activeParticipant = killer;
                    killer.LordKills++;
                    break;
                case eParticipationType.Guard:
                    before = killer.TotalEffort;
                    killer.TotalEffort += CalculateAwardFromParticipation(killer, partType);
                    activeParticipant = killer;
                    killer.GuardKills++;
                    break;
                case eParticipationType.Mob:
                    before = killer.TotalEffort;
                    killer.TotalEffort += CalculateAwardFromParticipation(killer, partType);
                    activeParticipant = killer;
                    killer.MobKills++;
                    break;
                case eParticipationType.PlayerDeath:
                    if (victim == null) return;
                    before = victim.TotalEffort;
                    victim.TotalEffort += CalculateAwardFromParticipation(killer, partType, victim);
                    activeParticipant = victim;
                    break;
                case eParticipationType.GuardDeath:
                    if (victim == null) return;
                    before = victim.TotalEffort;
                    victim.TotalEffort += CalculateAwardFromParticipation(victim, partType);
                    activeParticipant = victim;
                    break;
                case eParticipationType.WallRepair:
                    before = killer.TotalEffort;
                    killer.TotalEffort += CalculateAwardFromParticipation(killer, partType);
                    activeParticipant = killer;
                    break;
            }
            if(activeParticipant == null) return;
            if(activeParticipant.TotalEffort > 100) activeParticipant.TotalEffort = 100;
            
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
            frontierParticipant.Participator.Out.SendMessage($"Your war efforts have been rewarded with {gained} contribution points.\nYou now have a total of {frontierParticipant.TotalEffort} contribution points.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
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
                    
                    groupDifference = victim?.Participator.Group?.MemberCount ?? 1 - (killer.Participator.Group?.MemberCount ?? 1);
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
                    
                    if(victim.Participator.Level < 50) levelBonus = Math.Min((int)(value * (50 - killer.Participator.Level) * 0.1), value);
                    
                    groupDifference = killer.Participator.Group?.MemberCount ?? 1 - (victim.Participator.Group?.MemberCount ?? 1);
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

        public static void PlayerBountyCashIn(BTPlayer player, long amount)
        {
            if (player == null || amount < 1) return;
            var gained = (int)(amount * 0.1);
            var actualGained = player.FrontierParticipant.TotalEffort + gained > 100 ? 100 - player.FrontierParticipant.TotalEffort : gained;
            player.FrontierParticipant.TotalEffort = Math.Min(player.FrontierParticipant.TotalEffort + gained, 100);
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
    }
    
    public class FrontierParticipant
    {
        public GamePlayer Participator { get; private set; }
        public int PlayerKills = 0;
        public int LordKills = 0;
        public int GuardKills = 0;
        public int MobKills = 0;
        public int TotalEffort = 0;
        public long PersonalBountyPool = 0;
        public long StealableBountyPool = 0;


        public FrontierParticipant(GamePlayer participant)
        {
            Initialize(participant);
        }


        private void Initialize(GamePlayer participator)
        {
            Participator = participator;
            TotalEffort = 0;
            PlayerKills = 0;
            LordKills = 0;
            GuardKills = 0;
            MobKills = 0;
            PersonalBountyPool = 0;
            StealableBountyPool = 0;
        }

        public void ResetParticipation()
        {
            TotalEffort = 0;
            PlayerKills = 0;
            LordKills = 0;
            GuardKills = 0;
            MobKills = 0;
        }

        public void ResetKills()
        {
            PlayerKills = 0;
            LordKills = 0;
            GuardKills = 0;
            MobKills = 0;
        }
        
        public void ResetBountyPool()
        {
            PersonalBountyPool = 0;
            StealableBountyPool = 0;
            
            if (Participator is BTPlayer btPlayer && btPlayer.Settings != null)
            {
                btPlayer.Settings.PersonalBountyPool = PersonalBountyPool;
                btPlayer.Settings.StealableBountyPool = StealableBountyPool;
                btPlayer.Settings.LastBountyUpdate = DateTime.UtcNow;
                btPlayer.Settings.Dirty = true;
            }
        }
    }
}