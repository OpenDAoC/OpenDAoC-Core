using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using DOL.GS.PacketHandler;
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

        // private const long TICK_INTERVAL = 300000; // 5 minutes = 300000 ms
        private static readonly long TICK_INTERVAL = ServerProperties.Properties.FRONTIER_PARTICIPATION_AWARD_INTERVAL * 60000; //60000 = number of milliseconds in a minute
        
        public static void Tick(bool isDebugging = true)
        {
            GameLoop.CurrentServiceTick = SERVICE_NAME;
            Diagnostics.StartPerfCounter(SERVICE_NAME);

            if (lastAwardTick + TICK_INTERVAL <= GameLoop.GameLoopTime)
            {
                Debug($"ParticipationService trying to reward");
                //Console.WriteLine($"PROCESSING PARTICIPATION AWARDS");
                // List<Participant> list = EntityManager.UpdateAndGetAll<Participant>(EntityManager.EntityType.Participant, out int lastValidIndex);
                
                List<BTPlayer> list = ClientService.GetPlayers().Where(a => a.CurrentZone is {IsRvR: true, IsBG: false}).Select(a => a as BTPlayer).ToList();
                
                Debug($"There are {list.Count} participators");
                // Remove objects from one sub zone, and add them to another.
                Parallel.For(0, list.Count, i =>
                {
                    BTPlayer player = list[i];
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
                        log.Error($"Something went wrong with ParticipationService");
                    }
                });

                lastAwardTick = GameLoop.GameLoopTime;
            } else
            {
                if (isDebugging)
                {
                    //log.Info($"Not enough time has passed since last award tick. Last award tick was at {lastAwardTick} and current time is {GameLoop.GameLoopTime}");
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
            var awardRP = ServerProperties.Properties.FRONTIER_PARTICIPATION_RP_REWARD;
            var awardGold = ServerProperties.Properties.FRONTIER_PARTICIPATION_GOLD_REWARD;
            var awardBPs = ServerProperties.Properties.FRONTIER_PARTICIPATION_BP_REWARD;

            switch (part.TotalEffort)
            {
                case >=90:
                    //full award, no modification
                    break;
                case >=75:
                    awardXP = (int)Math.Round(awardXP * .8);
                    awardRP = (int)Math.Round(awardRP * .8);
                    awardGold = (int)Math.Round(awardGold * .8);
                    awardBPs = (int)Math.Round(awardBPs * .8);
                    break;
                case >=50:
                    awardXP = (int)Math.Round(awardXP * .65);
                    awardRP = (int)Math.Round(awardRP * .65);
                    awardGold = (int)Math.Round(awardGold * .65);
                    awardBPs = (int)Math.Round(awardBPs * .65);
                    break;
                case >=35:
                    awardXP = (int)Math.Round(awardXP * .4);
                    awardRP = (int)Math.Round(awardRP * .4);
                    awardGold = (int)Math.Round(awardGold * .4);
                    awardBPs = (int)Math.Round(awardBPs * .4);
                    break;
                case >=10:
                    awardXP = (int)Math.Round(awardXP * .2);
                    awardRP = (int)Math.Round(awardRP * .2);
                    awardGold = (int)Math.Round(awardGold * .2);
                    awardBPs = (int)Math.Round(awardBPs * .2);
                    break;
                case >0:
                    awardXP = (int)Math.Round(awardXP * .1);
                    awardRP = (int)Math.Round(awardRP * .1);
                    awardGold = (int)Math.Round(awardGold * .1);
                    awardBPs = (int)Math.Round(awardBPs * .1);
                    break;
            }

            Debug($"ParticipationService rewarded {participant.Name} with {awardXP} XP, {awardRP} RP, and {awardGold} gold.");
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
            int value = 0;
            double valueScalar = 1.0;
            if(killer.Participator.Level < 35) valueScalar = 0.5;
            switch (type)
            {
                case eParticipationType.Player:
                    if(killer.Participator.Level < victim?.Participator.Level) valueScalar = 2;
                    value = PLAYER_KILL_CONTRIBUTION;
                    break;
                case eParticipationType.Lord:
                    value = LORD_KILL_CONTRIBUTION;
                    break;
                case eParticipationType.Guard:
                    break;
                case eParticipationType.Mob:
                    break;
                case eParticipationType.PlayerDeath:
                    if(victim?.Participator.Level < killer.Participator.Level) valueScalar = 2;
                    value = DIE_TO_PLAYER_CONTRIBUTION;
                    break;
                case eParticipationType.GuardDeath:
                    break;
            }

            return Math.Max(0, (int)(value * valueScalar));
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