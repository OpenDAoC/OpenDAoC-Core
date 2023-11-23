using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using ECS.Debug;
using log4net;

namespace DOL.GS
{
    public enum eParticipationType
    {
        Player,
        Lord,
        Guard,
        Mob
    }
    
    public class ParticipationService
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
        private const string SERVICE_NAME = nameof(ParticipationService);

        private const int PLAYER_KILL_CONTRIBUTION = 20;
        private const int LORD_KILL_CONTRIBUTION = 10;
        private const int GUARD_KILL_CONTRIBUTION = 5;
        private const int MOB_KILL_CONTRIBUTION = 3;

        public static void Tick()
        {
            GameLoop.CurrentServiceTick = SERVICE_NAME;
            Diagnostics.StartPerfCounter(SERVICE_NAME);

            List<Participant> list = EntityManager.UpdateAndGetAll<Participant>(EntityManager.EntityType.Participant, out int lastValidIndex);
            
            // Remove objects from one sub zone, and add them to another.
            Parallel.For(0, lastValidIndex + 1, i =>
            {
                Participant participant = list[i];

                if (participant?.EntityManagerId.IsSet != true)
                    return;

                try
                {
                    ProcessAward(participant);
                    DecayParticipation(participant);
                }
                catch (Exception e)
                {
                    ServiceUtils.HandleServiceException(e, SERVICE_NAME, participant, participant.Participator);
                }
            });

            Diagnostics.StopPerfCounter(SERVICE_NAME);
        }

        private static void ProcessAward(Participant part)
        {
            GamePlayer participant = part.Participator;
            if (part.TotalEffort < 1) return;
            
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
            
            if(awardXP > 0) participant.GainExperience(eXPSource.Task, awardXP, false);
            if(awardRP > 0) participant.GainRealmPoints(awardRP, false);
            if(awardGold > 0) participant.AddMoney(Money.GetMoney(0,0,awardGold,Util.Random(99),Util.Random(99)));
        }

        private static void DecayParticipation(Participant part)
        {
            if (part.TotalEffort == 100) part.TotalEffort += 50; //add bonus award for being max participation
            part.TotalEffort /= 2;
        }

        private static void AddPlayerParticipation(Participant part, eParticipationType partType)
        {
            switch (partType)
            {
                case eParticipationType.Player:
                    part.TotalEffort += CalculateParticipationValue(part.PlayerKills, partType);
                    part.PlayerKills++;
                    break;
                case eParticipationType.Lord:
                    part.TotalEffort += CalculateParticipationValue(part.LordKills, partType);
                    part.LordKills++;
                    break;
                case eParticipationType.Guard:
                    part.TotalEffort += CalculateParticipationValue(part.GuardKills, partType);
                    part.GuardKills++;
                    break;
                case eParticipationType.Mob:
                    part.TotalEffort += CalculateParticipationValue(part.MobKills, partType);
                    part.MobKills++;
                    break;
            }
        }

        private static int CalculateParticipationValue(int currentKills, eParticipationType type)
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
            }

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

        public static void Create(GamePlayer participator)
        {
            if (EntityManager.TryReuse(EntityManager.EntityType.Participant, out Participant participant))
                participant.Initialize(participator);
            else
            {
                participant = new(participator);
                EntityManager.Add(participant);
            }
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
    }
}
