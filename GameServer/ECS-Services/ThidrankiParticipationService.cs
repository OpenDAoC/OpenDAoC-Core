using DOL.GS.API;
using DOL.GS.PacketHandler;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public sealed class ThidrankiParticipationService : GameServiceBase
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static long lastAwardTick = 0;

        private const int PLAYER_KILL_CONTRIBUTION = 10;
        private const int LORD_KILL_CONTRIBUTION = 50;
        private const int GUARD_KILL_CONTRIBUTION = 5;
        private const int MOB_KILL_CONTRIBUTION = 2;
        private const int WALL_REPAIR_CONTRIBUTION = 10;

        private const int DIE_TO_PLAYER_CONTRIBUTION = 35;
        private const int DIE_TO_GUARD_CONTRIBUTION = 3;

       // private const long TICK_INTERVAL = 300000; // 5 minutes = 300000 ms
        private const long TICK_INTERVAL = 300000; // 5 minutes = 300000 ms

        public static long AwardIntervalMs => TICK_INTERVAL;

        /// <summary>The base points the BT Map participation panel lists, in display order.</summary>
        public static readonly (string Key, int Points)[] DisplayRewards =
        {
            ("player", PLAYER_KILL_CONTRIBUTION),
            ("death", DIE_TO_PLAYER_CONTRIBUTION),
            ("guard", GUARD_KILL_CONTRIBUTION),
        };

        public static long NextTick
        {
            get
            {
                return lastAwardTick + TICK_INTERVAL;
            }
        }

        public static void Debug(string msg)
        {
            /*
            log.Info(msg);
            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
            {
                if ( player.Client.Account.PrivLevel >= (uint)ePrivLevel.Admin)
                {
                    player.Out.SendMessage(msg, eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                }
            }
            */
        }

        public static ThidrankiParticipationService Instance { get; }

        static ThidrankiParticipationService()
        {
            Instance = new();
        }

        public override void Tick()
        {
            if (lastAwardTick + TICK_INTERVAL <= GameLoop.GameLoopTime)
            {
                Debug($"ParticipationService trying to reward");
                // List<Participant> list = EntityManager.UpdateAndGetAll<Participant>(EntityManager.EntityType.Participant, out int lastValidIndex);

                List<BTPlayer> list = ClientService.Instance.GetPlayers().Where(a => a.CurrentZone != null && a.CurrentZone.ID == OldThidranki.ZoneId).Select(a => a as BTPlayer).ToList();

                Debug($"There are {list.Count} participators");
                // Remove objects from one sub zone, and add them to another.
                Parallel.For(0, list.Count, i =>
                {
                    BTPlayer player = list[i];
                    Debug($"rewarding {player.Name}");
                    ThidParticipant participant = player.ThidParticipant;

                    try
                    {

                        int previousPoints = participant.TotalEffort;
                        bool rewarded = ProcessAward(participant);

                        DecayParticipation(participant);
                        if (rewarded)
                        {
                            participant.Participator.Out.SendMessage($"Your war efforts have been rewarded with experience and realm points!\nYou now have a total of {participant.TotalEffort} contribution points.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                            if (participant.Participator is BTPlayer p && p.WebSocket != null)
                            {
                                p.WebSocket.SendPlayerInfo();
                            }
                        }

                    }
                    catch (Exception e)
                    {
                        log.Error($"Something went wrong with ParticipationService");
                        GameServiceUtils.HandleServiceException(e, ServiceName, player.Client, player);
                    }
                });
                Debug($"ParticipationService finished rewarding");

                lastAwardTick = GameLoop.GameLoopTime;
            } else
            {
                // Debug("PAricipationSErvice cant tick yet");
            }
        }

        //Returns true if the player received any type of award, false otherwise
        private static bool ProcessAward(ThidParticipant part)
        {
            GamePlayer participant = part.Participator;
            if (participant == null || part.TotalEffort < 1) return false;

            var awardXP = GameServer.ServerRules.GetExperienceForLiving(participant.Level) * Properties.THIDRANKI_PARTICIPATION_YELLOW_MOB_WORTH;

            var awardRP = (int)Math.Round(250 * (participant.LevelToUse/35.0));
            var awardGold = (int)Math.Round(1 * (participant.LevelToUse / 35.0));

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

        private static void DecayParticipation(ThidParticipant part)
        {
            if (part.TotalEffort == 100) part.TotalEffort += 50; //add bonus award for being max participation
            part.TotalEffort /= 2;
            if (part.TotalEffort < 10)
            {
                part.TotalEffort = 0;
            }

            part.ResetKills();
            
            if (part.Participator is BTPlayer btPlayer && btPlayer.Settings != null)
            {
                btPlayer.Settings.ThidTotalEffort = part.TotalEffort;
                btPlayer.Settings.ThidPlayerKills = part.PlayerKills;
                btPlayer.Settings.ThidLordKills = part.LordKills;
                btPlayer.Settings.ThidGuardKills = part.GuardKills;
                btPlayer.Settings.ThidMobKills = part.MobKills;
                btPlayer.Settings.LastThidUpdate = DateTime.UtcNow;
                btPlayer.Settings.Dirty = true;
            }
        }

        private static void AddPlayerParticipation(ThidParticipant part, eParticipationType partType)
        {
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
                    var mobAward = CalculateAwardFromParticipation(part.MobKills, partType);
                    
                    if (GameServer.KeepManager.ThidrankiCK?.Realm == part.Participator.Realm)
                        part.TotalEffort += mobAward;
                    else
                        part.TotalEffort += mobAward / 2;
                    
                    part.MobKills++;
                    break;
                case eParticipationType.PlayerDeath:
                    part.TotalEffort += CalculateAwardFromParticipation(0, eParticipationType.PlayerDeath);
                    break;
                case eParticipationType.GuardDeath:
                    part.TotalEffort += CalculateAwardFromParticipation(0, eParticipationType.GuardDeath);
                    break;
                case eParticipationType.WallRepair:
                    part.TotalEffort += CalculateAwardFromParticipation(0, eParticipationType.WallRepair);
                    break;
            }
            if (part.TotalEffort > 100) part.TotalEffort = 100;
            int gained = part.TotalEffort - before;
            if (gained > 0)
            {
                part.Participator.Out.SendMessage($"Your war efforts have been rewarded with {gained} contribution points.\nYou now have a total of {part.TotalEffort} contribution points.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                if (part.Participator is BTPlayer p && p.WebSocket != null)
                {
                    p.WebSocket.SendPlayerInfo();
                }

                if (part.Participator is BTPlayer btPlayer && btPlayer.Settings != null)
                {
                    btPlayer.Settings.ThidTotalEffort = part.TotalEffort;
                    btPlayer.Settings.ThidPlayerKills = part.PlayerKills;
                    btPlayer.Settings.ThidLordKills = part.LordKills;
                    btPlayer.Settings.ThidGuardKills = part.GuardKills;
                    btPlayer.Settings.ThidMobKills = part.MobKills;
                    btPlayer.Settings.LastThidUpdate = DateTime.UtcNow;
                    btPlayer.Settings.Dirty = true;
                }
            }

            //part.Participator.Out.SendMessage($"You now have {part.TotalEffort} participation points.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
        }

        private static int CalculateAwardFromParticipation(int currentKills, eParticipationType type)
        {
            int value = 0;
            switch (type)
            {
                case eParticipationType.Player:
                    value = PLAYER_KILL_CONTRIBUTION;// - (int)Math.Round((PLAYER_KILL_CONTRIBUTION/10.0) * currentKills);
                    break;
                case eParticipationType.Lord:
                    value = LORD_KILL_CONTRIBUTION;// - (int)Math.Round((LORD_KILL_CONTRIBUTION/10.0) * currentKills);
                    break;
                case eParticipationType.Guard:
                    value = GUARD_KILL_CONTRIBUTION;// - (int)Math.Round((GUARD_KILL_CONTRIBUTION/10.0) * currentKills);
                    break;
                case eParticipationType.Mob:
                    value = MOB_KILL_CONTRIBUTION;// - (int)Math.Round((MOB_KILL_CONTRIBUTION/10.0) * currentKills);
                    break;
                case eParticipationType.PlayerDeath:
                    value = DIE_TO_PLAYER_CONTRIBUTION;
                    break;
                case eParticipationType.GuardDeath:
                    value = DIE_TO_GUARD_CONTRIBUTION;
                    break;
                case eParticipationType.WallRepair:
                    value = WALL_REPAIR_CONTRIBUTION;
                    break;
            }
            

            return Math.Max(0, value);
        }

        private static void ResetParticipation(ThidParticipant part)
        {
            part.ResetParticipation();
        }

        private static void RemoveParticipant(ThidParticipant part)
        {
            part.TotalEffort = 0;
        }
         

        public static void PlayerKillsPlayer(BTPlayer killer)
        { 
            AddPlayerParticipation(killer.ThidParticipant, eParticipationType.Player);
        }
        
        public static void PlayerKillsGuard(BTPlayer killer)
        {
            AddPlayerParticipation(killer.ThidParticipant, eParticipationType.Guard);
        }
        
        public static void PlayerKillsLord(BTPlayer killer)
        { 
            AddPlayerParticipation(killer.ThidParticipant, eParticipationType.Lord);
        }
        
        public static void PlayerKillsMob(BTPlayer killer)
        { 
            AddPlayerParticipation(killer.ThidParticipant, eParticipationType.Mob);
        }

        public static void PlayerKillsNamedMob(BTPlayer killer, int points)
        {
            AwardExtraContribution(killer, points);
        }

        /// <summary>
        /// Adds contribution earned outside the participation table, such as a named kill's own
        /// points or the Siege Master realm standing bonus paying for a repair.
        /// </summary>
        public static void AwardExtraContribution(BTPlayer killer, int points)
        {
            if (killer == null || killer.CurrentZone?.ID != OldThidranki.ZoneId || points <= 0)
                return;

            ThidParticipant participant = killer.ThidParticipant;
            int before = participant.TotalEffort;
            participant.TotalEffort = Math.Min(100, before + points);
            int gained = participant.TotalEffort - before;
            if (gained <= 0)
                return;

            participant.Participator.Out.SendMessage($"Your war efforts have been rewarded with {gained} contribution points.\nYou now have a total of {participant.TotalEffort} contribution points.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            if (participant.Participator is BTPlayer btPlayer && btPlayer.WebSocket != null)
                btPlayer.WebSocket.SendPlayerInfo();

            if (killer.Settings != null)
            {
                killer.Settings.ThidTotalEffort = participant.TotalEffort;
                killer.Settings.LastThidUpdate = DateTime.UtcNow;
                killer.Settings.Dirty = true;
            }
        }

        public static void DiesToPlayer(BTPlayer deadGuy)
        { 
            AddPlayerParticipation(deadGuy.ThidParticipant, eParticipationType.PlayerDeath);
        }

        public static void DiesToGuard(BTPlayer deadGuy)
        {
            AddPlayerParticipation(deadGuy.ThidParticipant, eParticipationType.GuardDeath);
        }

        public static void PlayerRepairsWall(BTPlayer repairer)
        {
            AddPlayerParticipation(repairer.ThidParticipant, eParticipationType.WallRepair);
        }
    }

    public class ThidParticipant
    {
        public GamePlayer Participator { get; private set; }
        public int PlayerKills = 0;
        public int LordKills = 0;
        public int GuardKills = 0;
        public int MobKills = 0;
        public int TotalEffort = 0;


        public ThidParticipant(GamePlayer participant)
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
            
            if (Participator is BTPlayer btPlayer && btPlayer.Settings != null)
            {
                btPlayer.Settings.ThidTotalEffort = TotalEffort;
                btPlayer.Settings.ThidPlayerKills = PlayerKills;
                btPlayer.Settings.ThidLordKills = LordKills;
                btPlayer.Settings.ThidGuardKills = GuardKills;
                btPlayer.Settings.ThidMobKills = MobKills;
                btPlayer.Settings.LastThidUpdate = DateTime.UtcNow;
                btPlayer.Settings.Dirty = true;
            }
        }

        public void ResetKills()
        {
            PlayerKills = 0;
            LordKills = 0;
            GuardKills = 0;
            MobKills = 0;
            
            if (Participator is BTPlayer btPlayer && btPlayer.Settings != null)
            {
                btPlayer.Settings.ThidPlayerKills = PlayerKills;
                btPlayer.Settings.ThidLordKills = LordKills;
                btPlayer.Settings.ThidGuardKills = GuardKills;
                btPlayer.Settings.ThidMobKills = MobKills;
                btPlayer.Settings.LastThidUpdate = DateTime.UtcNow;
                btPlayer.Settings.Dirty = true;
            }
        }
    }
}
