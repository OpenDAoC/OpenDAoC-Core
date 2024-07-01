using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using ECS.Debug;
using log4net;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DOL.GS
{
    public enum eParticipationType
    {
        Player,
        Lord,
        Guard,
        Mob,
        PlayerDeath,
        GuardDeath
    }
    
    public class ParticipationService
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
        private const string SERVICE_NAME = nameof(ParticipationService);
        private static long lastAwardTick = 0;

        private const int PLAYER_KILL_CONTRIBUTION = 20;
        private const int LORD_KILL_CONTRIBUTION = 50;
        private const int GUARD_KILL_CONTRIBUTION = 5;
        private const int MOB_KILL_CONTRIBUTION = 3;

        private const int DIE_TO_PLAYER_CONTRIBUTION = 10;
        private const int DIE_TO_GUARD_CONTRIBUTION = 3;

        private const long TICK_INTERVAL = 300000; // 5 minutes = 300000 ms

        public static HashSet<Participant> AllParticipants = new HashSet<Participant>();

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
        public static void Tick(bool isDebugging = false)
        {
            GameLoop.CurrentServiceTick = SERVICE_NAME;
            Diagnostics.StartPerfCounter(SERVICE_NAME);

            if (lastAwardTick + TICK_INTERVAL <= GameLoop.GameLoopTime)
            {
                Debug($"ParticipationService trying to reward");
                //Console.WriteLine($"PROCESSING PARTICIPATION AWARDS");
                List<Participant> list = EntityManager.UpdateAndGetAll<Participant>(EntityManager.EntityType.Participant, out int lastValidIndex);

                Debug($"There are {list.Count} participators");
                // Remove objects from one sub zone, and add them to another.
                Parallel.For(0, lastValidIndex + 1, i =>
                {
                    Participant participant = list[i];

                    if (participant?.EntityManagerId.IsSet != true)
                        return;

                    try
                    {

                        int previousPoints = participant.TotalEffort;
                        bool rewarded = ProcessAward(participant);

                        DecayParticipation(participant);
                        if (rewarded)
                        {
                            participant.Participator.Out.SendMessage($"Your war efforts have been rewarded with experience and realm points!\nYou now have a total of {previousPoints} contribution points.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        }
                        AllParticipants.Add(participant);
                    }
                    catch (Exception e)
                    {
                        log.Error($"Something went wrong with ParticipationService");
                        ServiceUtils.HandleServiceException(e, SERVICE_NAME, participant, participant.Participator);
                    }
                });
                Debug($"ParticipationService finished rewarding");

                lastAwardTick = GameLoop.GameLoopTime;
            } else
            {
                if (isDebugging)
                {
                    Debug("PAricipationSErvice cant tick yet");
                }
            }

            Diagnostics.StopPerfCounter(SERVICE_NAME);
        }

        //Returns true if the player received any type of award, false otherwise
        private static bool ProcessAward(Participant part)
        {
            GamePlayer participant = part.Participator;
            if (participant == null || part.TotalEffort < 1) return false;
            
            var awardXP = (int)Math.Round((participant.ExperienceForNextLevel - participant.ExperienceForCurrentLevel) * 0.3 * (1 - participant.Level/100.0));
            var awardRP = (int)Math.Round(300 * (participant.Level/35.0));
            var awardGold = (int)Math.Round(20 * (participant.Level/35.0));

            switch (part.TotalEffort)
            {
                case >=90:
                    //full award, no modification
                    break;
                case >=75:
                    awardXP = (int)Math.Round(awardXP * .8);
                    awardRP = (int)Math.Round(awardRP * .8);
                    awardGold = (int)Math.Round(awardGold * .8);
                    break;
                case >=50:
                    awardXP = (int)Math.Round(awardXP * .65);
                    awardRP = (int)Math.Round(awardRP * .65);
                    awardGold = (int)Math.Round(awardGold * .65);
                    break;
                case >=35:
                    awardXP = (int)Math.Round(awardXP * .4);
                    awardRP = (int)Math.Round(awardRP * .4);
                    awardGold = (int)Math.Round(awardGold * .4);
                    break;
                case >=10:
                    awardXP = (int)Math.Round(awardXP * .2);
                    awardRP = (int)Math.Round(awardRP * .2);
                    awardGold = (int)Math.Round(awardGold * .2);
                    break;
                case >0:
                    awardXP = (int)Math.Round(awardXP * .1);
                    awardRP = (int)Math.Round(awardRP * .1);
                    awardGold = (int)Math.Round(awardGold * .1);
                    break;
            }

            Debug($"ParticipationService rewarded {participant.Name}");
            if (awardXP > 0) participant.GainExperience(eXPSource.Task, awardXP, false);
            if(awardRP > 0) participant.GainRealmPoints(awardRP, false);
            if(awardGold > 0) participant.AddMoney(EMoneySource.Participation, Money.GetMoney(0,0,awardGold,Util.Random(99),Util.Random(99)));


            if (awardXP > 0 || awardRP > 0 || awardGold > 0) return true;

            return false;
        }

        private static void DecayParticipation(Participant part)
        {
            if (part.TotalEffort == 100) part.TotalEffort += 50; //add bonus award for being max participation
            part.TotalEffort /= 2;
            
            part.ResetKills();
        }

        private static void AddPlayerParticipation(Participant part, eParticipationType partType)
        {
            //Console.WriteLine($"Calculating participation for {part.Participator.Name} for type {partType} | totalEffort before {part.TotalEffort}");
            int before = part.TotalEffort;
            switch (partType)
            {
                case eParticipationType.Player:
                    part.TotalEffort += CalculateAwardFromParticipation(part.PlayerKills, partType);
                    part.PlayerKills++;
                    break;
                case eParticipationType.Lord:
                    part.TotalEffort += CalculateAwardFromParticipation(part.LordKills, partType);
                    part.LordKills++;
                    break;
                case eParticipationType.Guard:
                    part.TotalEffort += CalculateAwardFromParticipation(part.GuardKills, partType);
                    part.GuardKills++;
                    break;
                case eParticipationType.Mob:
                    part.TotalEffort += CalculateAwardFromParticipation(part.MobKills, partType);
                    part.MobKills++;
                    break;
                case eParticipationType.PlayerDeath:
                    part.TotalEffort += CalculateAwardFromParticipation(0, eParticipationType.PlayerDeath);
                    break;
                case eParticipationType.GuardDeath:
                    part.TotalEffort += CalculateAwardFromParticipation(0, eParticipationType.GuardDeath);
                    break;
            }

            if (part.TotalEffort > 100) part.TotalEffort = 100;
            int gained = part.TotalEffort - before;
            if (gained > 0)
            {
                part.Participator.Out.SendMessage($"Your war efforts have been rewarded with {gained} contribution points.\nYou now have a total of {part.TotalEffort} contribution points.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
            //part.Participator.Out.SendMessage($"You now have {part.TotalEffort} participation points.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
        }

        private static int CalculateAwardFromParticipation(int currentKills, eParticipationType type)
        {
            int value = 0;
            switch (type)
            {
                case eParticipationType.Player:
                    value = PLAYER_KILL_CONTRIBUTION - (int)Math.Round((PLAYER_KILL_CONTRIBUTION/10.0) * currentKills);
                    break;
                case eParticipationType.Lord:
                    value = LORD_KILL_CONTRIBUTION - (int)Math.Round((LORD_KILL_CONTRIBUTION/10.0) * currentKills);
                    break;
                case eParticipationType.Guard:
                    value = GUARD_KILL_CONTRIBUTION - (int)Math.Round((GUARD_KILL_CONTRIBUTION/10.0) * currentKills);
                    break;
                case eParticipationType.Mob:
                    value = MOB_KILL_CONTRIBUTION - (int)Math.Round((MOB_KILL_CONTRIBUTION/10.0) * currentKills);
                    break;
                case eParticipationType.PlayerDeath:
                    value = DIE_TO_PLAYER_CONTRIBUTION;
                    break;
                case eParticipationType.GuardDeath:
                    value = DIE_TO_GUARD_CONTRIBUTION;
                    break;
            }
            
            //Console.WriteLine($"calculate value for {currentKills} previous kills of {type}: {value}");

            return Math.Max(0, value);
        }

        private static void ResetParticipation(Participant part)
        {
            part.ResetParticipation();
        }

        private static void RemoveParticipant(Participant part)
        {
            part.TotalEffort = 0;
            EntityManager.Remove(part);
        }

        private static Participant GetParticipantForPlayer(GamePlayer player)
        {
            var participant = AllParticipants.FirstOrDefault(p => p.Participator != null && p.Participator.Equals(player));
            if(participant == null) participant = Participant.Create(player);
            return participant;
        }

        public static void PlayerKillsPlayer(GamePlayer killer)
        {
            var participant = GetParticipantForPlayer(killer);
            AddPlayerParticipation(participant, eParticipationType.Player);
        }
        
        public static void PlayerKillsGuard(GamePlayer killer)
        {
            var participant = GetParticipantForPlayer(killer);
            AddPlayerParticipation(participant, eParticipationType.Guard);
        }
        
        public static void PlayerKillsLord(GamePlayer killer)
        {
            var participant = GetParticipantForPlayer(killer);
            AddPlayerParticipation(participant, eParticipationType.Lord);
        }
        
        public static void PlayerKillsMob(GamePlayer killer)
        {
            var participant = GetParticipantForPlayer(killer);
            AddPlayerParticipation(participant, eParticipationType.Mob);
        }

        public static void DiesToPlayer(GamePlayer deadGuy)
        {
            var participant = GetParticipantForPlayer(deadGuy);
            AddPlayerParticipation(participant, eParticipationType.PlayerDeath);
        }

        public static void DiesToGuard(GamePlayer deadGuy)
        {
            var participant = GetParticipantForPlayer(deadGuy);
            AddPlayerParticipation(participant, eParticipationType.GuardDeath);
        }
    }

    public class Participant : IManagedEntity
    {
        public GamePlayer Participator { get; private set; }
        public int PlayerKills = 0;
        public int LordKills = 0;
        public int GuardKills = 0;
        public int MobKills = 0;
        public int TotalEffort = 0;
        
        public EntityManagerId EntityManagerId { get; set; } = new(EntityManager.EntityType.Participant, true);

        private Participant(GamePlayer participant)
        {
            Initialize(participant);
        }

        public static Participant Create(GamePlayer participator)
        {
            if (EntityManager.TryReuse(EntityManager.EntityType.Participant, out Participant participant, out int index))
                participant.Initialize(participator);
            else
            {
                participant = new(participator);
                EntityManager.Add(participant);
                ParticipationService.AllParticipants.Add(participant);
            }
            
            return participant;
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
