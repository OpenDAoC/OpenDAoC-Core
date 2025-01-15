using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using ECS.Debug;
using log4net;

namespace DOL.GS
{
    public class FrontierParticipationService
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
        private const string SERVICE_NAME = nameof(FrontierParticipationService);
        private static long lastAwardTick = 0;

        private const int PLAYER_KILL_CONTRIBUTION = 25;
        private const int LORD_KILL_CONTRIBUTION = 50;
        //private const int GUARD_KILL_CONTRIBUTION = 5;
        //private const int MOB_KILL_CONTRIBUTION = 2;

        private const int DIE_TO_PLAYER_CONTRIBUTION = 15;
        //private const int DIE_TO_GUARD_CONTRIBUTION = 3;

        private static long AWARD_INTERVAL = Properties.FRONTIER_PARTICIPATION_AWARD_INTERVAL * 60000;
        
        public static void Tick(bool isDebugging = false)
        {
            GameLoop.CurrentServiceTick = SERVICE_NAME;
            Diagnostics.StartPerfCounter(SERVICE_NAME);
            
            if (lastAwardTick + AWARD_INTERVAL <= GameLoop.GameLoopTime)
            {
                Debug($"ParticipationService trying to reward");
                //Console.WriteLine($"PROCESSING PARTICIPATION AWARDS");
                // List<Participant> list = EntityManager.UpdateAndGetAll<Participant>(EntityManager.EntityType.Participant, out int lastValidIndex);
                
                List<BTPlayer> list = ClientService.GetPlayers()
                .Where(a => a is BTPlayer {FrontierParticipant.TotalEffort: > 0})
                .Select(a => a as BTPlayer)
                .ToList();
                
                Debug($"There are {list.Count} participators");
                // Remove objects from one sub zone, and add them to another.
                Parallel.For(0, list.Count, i =>
                {
                    if(list[i] == null || list[i] is not BTPlayer) return;
                    BTPlayer player = list[i];
                    if(player is null) return;
                    FrontierParticipant participant = player.FrontierParticipant;

                    Debug($"rewarding {participant.Participator.Name}");
                    try
                    {
                        bool rewarded = ProcessAward(participant);
                        

                        DecayParticipation(participant);
                        if (rewarded)
                        {
                            participant.Participator.Out.SendMessage($"Your war efforts have been rewarded with experience and realm points!\nYou now have a total of {participant.TotalEffort} contribution points.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        }
                    }
                    catch (Exception e)
                    {
                        log.Error($"Something went wrong with ParticipationService", e);
                    }
                });

                lastAwardTick = GameLoop.GameLoopTime;
            } else
            {
                if (isDebugging)
                {
                    log.Info($"Not enough time has passed since last award tick. Last award tick was at {lastAwardTick} and current time is {GameLoop.GameLoopTime}");
                }
            }

            Diagnostics.StopPerfCounter(SERVICE_NAME);
        }
        
        public static void Debug(string msg)
        {
            
            log.Info(msg);
            foreach (GamePlayer player in ClientService.GetPlayers())
            {
                if ( player.Client.Account.PrivLevel >= (uint)ePrivLevel.Admin)
                {
                    player.Out.SendMessage(msg, eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                }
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
            var awardScalar = 1.0;

            switch (part.TotalEffort)
            {
                case >=90:
                    //full award, no modification
                    break;
                case >=75:
                   awardScalar = 0.8;
                    break;
                case >=50:
                    awardScalar = 0.65;
                    break;
                case >=35:
                    awardScalar = 0.4;
                    break;
                case >=10:
                    awardScalar = 0.2;
                    break;
                case >0:
                    awardScalar = 0.1;
                    break;
            }

            switch (participant.Level)
            {
                case >= 70:
                    awardRP = 1;
                    break;
                case >= 60:
                    awardRP = (int)(awardRP * 0.05); //5% of normal
                    break;
                case >= 50:
                    awardRP = (int)(awardRP * 0.25); //25% of normal
                    break;
                case >= 40:
                    awardRP = (int)(awardRP * 0.7); //70% of normal
                    break;
                case < 40:
                    break; //full value
            }
            
            awardXP = (int)Math.Round(awardXP * awardScalar);
            awardRP = (int)Math.Round(awardRP * awardScalar);
            awardGold = (int)Math.Round(awardGold * awardScalar);
            awardBPs = (int)Math.Round(awardBPs * awardScalar);
            
            log.Info($"Awards for {participant.Name} | XP: {awardXP} | RP: {awardRP} | Gold: {awardGold} | BPs: {awardBPs} | awardScalar: {awardScalar} | TotalEffort: {part.TotalEffort} | base RP {awardRP/awardScalar}");
            if(awardXP > 0) participant.GainExperience(eXPSource.Task, awardXP, false);
            if(awardRP > 0) participant.GainRealmPoints(awardRP, false);
            if(awardGold > 0) participant.AddMoney(EMoneySource.Participation, Money.GetMoney(0,0,awardGold,Util.Random(99),Util.Random(99)));
            if(awardBPs > 0) participant.GainBountyPoints(awardBPs, false);


            if (awardXP > 0 || awardRP > 0 || awardGold > 0 || awardBPs > 0) return true;
            
            return false;
        }
        
        private static void DecayParticipation(FrontierParticipant part)
        {
            if (part.TotalEffort == 100) part.TotalEffort += 50; //add bonus award for being max participation
            part.TotalEffort /= 2;
            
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
            }
            if(activeParticipant == null) return;
            if(activeParticipant.TotalEffort > 100) activeParticipant.TotalEffort = 100;
            
            int gained = activeParticipant.TotalEffort - before;
            if (gained > 0)
                activeParticipant.Participator.Out.SendMessage($"Your war efforts have been rewarded with {gained} contribution points.\nYou now have a total of {activeParticipant.TotalEffort} contribution points.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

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
                    
                    groupDifference = victim?.Participator.Group.MemberCount - (killer.Participator.Group?.MemberCount ?? 1);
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
                    
                    groupDifference = killer.Participator.Group.MemberCount - (victim.Participator.Group?.MemberCount ?? 1);
                    if(groupDifference is > 0) groupBonus = Math.Min((int)(value * (groupDifference * 0.2)), value);
                    
                    value += levelBonus + groupBonus;
                    break;
                case eParticipationType.GuardDeath:
                    break;
            }

            return Math.Max(0, value);
        }
        
        public static void PlayerKillsPlayer(BTPlayer killer, BTPlayer victim)
        {
            if (killer == null || victim == null) return;
            AddPlayerParticipation(killer.FrontierParticipant, victim.FrontierParticipant, eParticipationType.Player);
        }
        
        public static void PlayerKillsGuard(BTPlayer killer)
        {
            AddPlayerParticipation(killer.FrontierParticipant, eParticipationType.Guard);
        }
        
        public static void PlayerKillsLord(BTPlayer killer)
        { 
            AddPlayerParticipation(killer.FrontierParticipant, eParticipationType.Lord);
        }
        
        public static void PlayerKillsMob(BTPlayer killer)
        { 
            AddPlayerParticipation(killer.FrontierParticipant, eParticipationType.Mob);
        }

        public static void DiesToPlayer(BTPlayer killer, BTPlayer victim)
        { 
            if(killer == null || victim == null) return;
            AddPlayerParticipation(killer.FrontierParticipant, victim.FrontierParticipant, eParticipationType.PlayerDeath);
        }

        public static void DiesToGuard(BTPlayer deadGuy)
        { 
            AddPlayerParticipation(deadGuy.FrontierParticipant, eParticipationType.GuardDeath);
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
    }
}