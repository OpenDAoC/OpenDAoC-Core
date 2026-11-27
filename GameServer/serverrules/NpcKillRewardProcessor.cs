using Blackthorn.GS;
using Blackthorn.GS.Experience;
using Blackthorn.GS.Tasks;
using DOL.AI.Brain;
using DOL.Events;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using static DOL.GS.ServerRules.IServerRules;

namespace DOL.GS.ServerRules
{
    // Processes the XP/RP/BP rewards granted to a player for an NPC kill.
    // Structure follows OpenDAoC's NpcKillRewardProcessor refactor; the reward
    // logic itself is blackthorn's (bolster scaling, downlevel camp penalty,
    // frontier-mob BP, unique-class group bonus, RvR/PvE XP rate,
    // custom XP stats display).
    public ref struct NpcKillRewardProcessor
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private readonly GamePlayer _player;
        private readonly GameNPC _npc;
        private readonly EntityCountTotalDamagePair _entityStats;
        private readonly double _npcTotalDamage;
        private readonly Dictionary<Group, EntityCountTotalDamagePair> _groupStats;
        private readonly bool _isGrouped;
        private readonly bool _xpChargeReserved;

        // Null unless the `log_group_xp_audit` server property is enabled and the player is grouped.
        private readonly GroupXpAuditEntry _audit;

        private double _damagePercent;
        private long _baseXpReward;
        private long _xpCap;
        private long _campBonus;
        private long _groupBonus;
        private long _guildBonus;
        private long _bafBonus;
        private long _outpostBonus;
        private ZoneXpBonusBreakdown _zoneXpBreakdown;
        private long _xpChargeBonus;
        private long _totalReward;
        private bool _modifiedByDamage;
        private int _downlevelXpPenaltyPercent;

        // Shared with `CalculateCampBonus`: an NPC alive this long without being killed has a fully rested camp.
        private static long CampRestThreshold => Properties.CAMP_REST_MINUTES * 60000L;

        public NpcKillRewardProcessor(
            GamePlayer player,
            GameNPC npc,
            EntityCountTotalDamagePair entityStats,
            double npcTotalDamage,
            Dictionary<Group, EntityCountTotalDamagePair> groupStats,
            bool isGrouped,
            GroupXpAuditEntry audit = null,
            bool xpChargeReserved = false)
        {
            _player = player;
            _npc = npc;
            _entityStats = entityStats;
            _npcTotalDamage = npcTotalDamage;
            _groupStats = groupStats;
            _isGrouped = isGrouped;
            _xpChargeReserved = xpChargeReserved;
            _audit = audit;

            _damagePercent = 0;
            _baseXpReward = 0;
            _xpCap = 0;
            _campBonus = 0;
            _groupBonus = 0;
            _guildBonus = 0;
            _bafBonus = 0;
            _outpostBonus = 0;
            _zoneXpBreakdown = ZoneXpBonusBreakdown.None;
            _xpChargeBonus = 0;
            _totalReward = 0;
            _modifiedByDamage = false;
            _downlevelXpPenaltyPercent = 0;
        }

        public void ProcessRewards()
        {
            if (_npc.CanAwardKillExperience)
                _baseXpReward = _isGrouped ? CalculateNpcExperienceModifiedByGroupOrBattlegroup() : CalculateNpcExperience();

            if (_audit != null)
            {
                _audit.Level = _player.Level;
                _audit.LevelToUse = _player.LevelToUse;
                _audit.BaseXpBeforeCap = _baseXpReward;
            }

            if (_player.CurrentZone is {IsBG: true})
            {
                // Only award mob participation if this isn't a guard (guards have their own participation system)
                if (!(_npc is GameKeepGuard))
                    ThidrankiParticipationService.PlayerKillsMob(_player as BTPlayer); //register participation
            }

            _damagePercent = CalculateDamagePercent();
            _modifiedByDamage = _damagePercent < 1.0;

            RewardRealmPoints();
            RewardBountyPoints();

            _xpCap = CalculateXpCap();
            _baseXpReward = Math.Min(_baseXpReward, _xpCap);

            if (_audit != null)
            {
                _audit.DamagePercent = _damagePercent;
                _audit.XpCap = _xpCap;
                _audit.BaseXpAfterCap = _baseXpReward;
            }

            if (_baseXpReward <= 0)
            {
                if (_audit != null)
                    _audit.StoppedAt = "baseXpReward<=0AfterCap";

                return;
            }

            // This has to be done after capping xp, otherwise a very low level player could simply tag any high level mob and hit the cap.
            _baseXpReward = (long) (_baseXpReward * _damagePercent);

            _downlevelXpPenaltyPercent = CalculateDownlevelXpPenaltyPercent();

            if (_downlevelXpPenaltyPercent > 0)
            {
                _baseXpReward = _baseXpReward * (100 - _downlevelXpPenaltyPercent) / 100;

                if (_baseXpReward <= 0)
                {
                    if (_audit != null)
                    {
                        _audit.BaseXpAfterDamage = _baseXpReward;
                        _audit.DownlevelXpPenaltyPercent = _downlevelXpPenaltyPercent;
                        _audit.StoppedAt = "baseXpReward<=0AfterDownlevelPenalty";
                    }

                    return;
                }
            }

            if (_audit != null)
            {
                _audit.BaseXpAfterDamage = _baseXpReward;
                _audit.DownlevelXpPenaltyPercent = _downlevelXpPenaltyPercent;
            }

            // RVR vs PVE overall XP rate. SHOULD NOT BE USED ANYWHERE ELSE
            if (_player.Level > 4)
            {
                if (_player.CurrentRegion.IsRvR || _player.CurrentZone.IsRvR)
                    _baseXpReward = (long) (_baseXpReward * Properties.RvR_XP_RATE);
                else
                    _baseXpReward = (long) (_baseXpReward * Properties.XP_RATE);
            }

            _campBonus = CalculateCampBonus(out double campBonusPercent);
            _groupBonus = CalculateGroupBonus(out double groupBonusPercent);
            _guildBonus = CalculateGuildBonus(out double guildBonusPercent);
            _bafBonus = CalculateBafBonus(out double bafBonusPercent);
            _outpostBonus = ZoneBonus.GetPlayerXPBonusAmount(_player, _baseXpReward, out _zoneXpBreakdown);
            double outpostBonusPercent = _zoneXpBreakdown.TotalPercent / 100.0;
            _xpChargeBonus = CalculateXpChargeBonus();

            GainedExperienceEventArgs arguments = new(_npc, _baseXpReward, _campBonus, _groupBonus, _guildBonus, _bafBonus, _outpostBonus, true, true, eXPSource.NPC, campBonusPercent, groupBonusPercent, guildBonusPercent, bafBonusPercent, outpostBonusPercent, _downlevelXpPenaltyPercent, _xpChargeBonus);
            _totalReward = arguments.ExpTotal;

            ShowXpStatsToPlayer();

            if (_audit != null)
            {
                _audit.CampBonus = _campBonus;
                _audit.GroupBonus = _groupBonus;
                _audit.GuildBonus = _guildBonus;
                _audit.BafBonus = _bafBonus;
                _audit.OutpostBonus = _outpostBonus;
                _audit.XpChargeBonus = _xpChargeBonus;
                _audit.TotalReward = _totalReward;

                // Captured around the call because a level up here changes the state that later members of the
                // same group read back when their own rewards are calculated.
                _audit.LevelBefore = _player.Level;
                _player.GainExperience(arguments);
                _audit.LevelAfter = _player.Level;
                return;
            }

            _player.GainExperience(arguments);
        }

        private double CalculateDamagePercent()
        {
            double damagePercent = _entityStats.Damage / _npcTotalDamage;

            if (damagePercent > 1.0)
            {
                if (log.IsErrorEnabled)
                    log.Error($"{nameof(damagePercent)} in AwardPlayerOnNpcKill was superior to 1 ({_entityStats.Damage} / {_npcTotalDamage})");

                damagePercent = 1.0;
            }

            return damagePercent;
        }

        private void RewardRealmPoints()
        {
            int npcRpValue = _npc.RealmPointsValue;
            int realmPoints;

            // Keeps and tower captures reward full RP and BP.
            if (_npc is GuardLord)
                realmPoints = npcRpValue;
            else
            {
                int rpCap = _player.RealmPointsValue * 2;
                realmPoints = Math.Min(rpCap, (int) (npcRpValue * _damagePercent));
            }

            if (realmPoints > 0)
                _player.GainRealmPoints(realmPoints);
        }

        private int CalculateFrontierMobBPValue()
        {
            int bpValue = _npc.BountyPointsValue;
            if (bpValue == 0)
            {
                var playerToUseForCalc = _player;
                if (_player.Group != null)
                    playerToUseForCalc = _player.Group.GetPlayersInTheGroup().OrderByDescending(p => p.Level).FirstOrDefault(); //get highest level member in group
                if (playerToUseForCalc == null)
                    return bpValue;

                if (playerToUseForCalc.Level < 35)
                    bpValue = 25 + (_npc.Level - playerToUseForCalc.Level);
                else if (playerToUseForCalc.Level is >= 35 and < 50)
                    bpValue = 55 + (_npc.Level > playerToUseForCalc.Level ? 2 * (_npc.Level - playerToUseForCalc.Level) : (_npc.Level - playerToUseForCalc.Level));
                else
                    bpValue = 40 + (_npc.Level - playerToUseForCalc.Level);

                var conDifference = CharacterConLevelGrid.GetConColor(_player.GetConLevel(_npc));
                if (conDifference == ConColor.Blue)
                    bpValue = (int)(bpValue * 0.6);
                else if (conDifference == ConColor.Green)
                    bpValue = (int)(bpValue * 0.8);
            }

            return bpValue / 3;
        }

        private void RewardBountyPoints()
        {
            int npcBpValue = _npc.BountyPointsValue;

            // [BT]
            if (npcBpValue == 0 && (_npc.CurrentZone.IsRvR || _npc.CurrentZone.ID == 249))
                npcBpValue = CalculateFrontierMobBPValue();

            int bpCap = _player.BountyPointsValue * 2;
            int bountyPoints;

            // [BT]
            if (_npc is GuardLord)
            {
                npcBpValue *= 25;
                bpCap *= 25;
            }
            else if (_npc is GameKeepGuard)
                npcBpValue *= 2;
            else if (_npc is FrontierNamedMob)
                npcBpValue = (int) (npcBpValue * 7.5);

            // Keep and Tower captures reward full RP and BP value to each player.
            if (_npc is GuardLord)
                bountyPoints = npcBpValue;
            else
            {
                bountyPoints = Math.Min(bpCap, (int) (npcBpValue * _damagePercent));
            }

            // [BT]
            if (bountyPoints > 0)
            {
                if (_player.Group != null)
                {
                    var splitValue = bountyPoints / _player.Group.MemberCount;
                    _player.GainBountyPoints(splitValue);
                }
                else
                    _player.GainBountyPoints(bountyPoints);
            }
        }

        private long CalculateNpcExperience()
        {
            // [BT] Stuff - IF you're bolstered (real level 10, bolstered to a 35) and kill a blue in Thid, you should be rewarded as if you killed a blue outside of thid
            if (_player != null && AbstractServerRules.UsesBolsteredExperienceScaling(_player) && (_player.Group == null || _player.Group.MemberCount == 1))
            {
                int conLevel = GameObject.GetConLevel(_player.LevelToUse, _npc.Level);
                double doo = CharacterConLevelGrid.GetLevelFromCharacterConLevel(_player.Level, conLevel);
                return _player.GetExperienceValueForLevel((int)doo);
            }
            return _npc.ExperienceValue;
        }

        private long CalculateNpcExperienceModifiedByGroupOrBattlegroup()
        {
            EntityCountTotalDamagePair entityCountTotalDamagePair = _entityStats;

            // [BT] Stuff - IF you're bolstered (real level 10, bolstered to a 35) and kill a blue in Thid, you should be rewarded as if you killed a blue outside of thid
            if (_player != null && AbstractServerRules.UsesBolsteredExperienceScaling(_player) && (_player.Group == null || _player.Group.MemberCount == 1))
            {
                int conLevel = GameObject.GetConLevel(_player.LevelToUse, _npc.Level);
                double doo = CharacterConLevelGrid.GetLevelFromCharacterConLevel(_player.Level, conLevel);
                return _player.GetExperienceValueForLevel((int)doo);
            }

            int memberCount = entityCountTotalDamagePair.Count;

            if (memberCount <= 1)
                return _npc.ExperienceValue;

            int highestLevel = entityCountTotalDamagePair.HighestLevel;

            /*
            * http://www.camelotherald.com/more/110.shtml
            *
            * All group experience is divided evenly amongst group members, if they are in the same level range. What's a level range? One color range.
            * If everyone in the group cons yellow to each other (or high blue, or low orange), experience will be shared out exactly evenly, with no leftover points.
            * How can you determine a color range? Simple - Level divided by ten plus one. So, to a level 40 player (40/10 + 1), 36-40 is yellow, 31-35 is blue,
            * 26-30 is green, and 25-less is gray. But for everyone in the group to get the maximum amount of experience possible, the encounter must be a challenge to
            * the group. If the group has two people, the monster must at least be (con) yellow to the highest level member. If the group has four people, the monster
            * must at least be orange. If the group has eight, the monster must at least be red.
            *
            * If "challenge code" has been activated, then the experience is divided roughly like so in a group of two (adjust the colors up if the group is bigger): If
            * the monster was blue to the highest level player, each lower level group member will ROUGHLY receive experience as if they soloed a blue monster.
            * Ditto for green. As everyone knows, a monster that cons gray to the highest level player will result in no exp for anyone. If the monster was high blue,
            * challenge code may not kick in. It could also kick in if the monster is low yellow to the high level player, depending on the group strength of the pair.
            */

            long mobExperienceValue = AbstractServerRules.GetMobExperienceValueForGroupChallenge(
                highestLevel,
                _player,
                _npc,
                out ConColor conColorForHighestLevelPlayerInGroup);

            if (_audit != null)
            {
                _audit.HighestLevelPlayerConColor = conColorForHighestLevelPlayerInGroup;
                _audit.HighestLevelPlayerName = highestLevel.ToString();
            }

            if (conColorForHighestLevelPlayerInGroup is ConColor.Grey)
                return 0;

            double groupExperienceFactor = GroupExperienceScaling.GetFactor(memberCount, Properties.GROUP_XP_SCALING);

            if (_player.XPLogState is eXPLogState.Verbose)
                _player.Out.SendMessage($"Base XP uses {groupExperienceFactor * 100:0.##}% group scaling for {memberCount} eligible contributors", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            ConColor conColorThreshold;

            // Thresholds according to the comment above. We use the same one for battlegroups.
            if (memberCount >= 4)
                conColorThreshold = ConColor.Orange;
            else
                conColorThreshold = ConColor.Yellow;

            // If the con color for the highest level player in the group is above the threshold for "challenge code" to be activated.
            if (conColorForHighestLevelPlayerInGroup >= conColorThreshold)
                return GroupExperienceScaling.Scale(mobExperienceValue, memberCount, Properties.GROUP_XP_SCALING);

            // If we're checking the highest level player, or if the npc is of the same or higher con level for us.
            // We shouldn't try to treat the NPC as if it was of a different con color if it's already of that color to us (this could raise or lower the experience).
            if (_player.LevelToUse == highestLevel || CharacterConLevelGrid.GetConColor(_player.GetConLevel(_npc)) <= conColorForHighestLevelPlayerInGroup)
                return GroupExperienceScaling.Scale(mobExperienceValue, memberCount, Properties.GROUP_XP_SCALING);

            // Find an adequate NPC level so that its con color for the player being handled matches the con color of the highest level player in the group.
            // If it's below yellow, loop downwards; if it's above yellow, loop upwards; if it's yellow, use our own level.
            // We have to check every level starting from the player's. This isn't very efficient but there shouldn't be too many iterations.
            int level = 0;

            if (conColorForHighestLevelPlayerInGroup < ConColor.Yellow)
            {
                // Downwards loop. Return the first level found.
                for (int i = _player.LevelToUse - 1; i > 0; i--)
                {
                    if (CharacterConLevelGrid.GetConColor(CharacterConLevelGrid.GetConLevel(_player.LevelToUse, i)) == conColorForHighestLevelPlayerInGroup)
                    {
                        level = i;
                        break;
                    }
                }
            }
            else if (conColorForHighestLevelPlayerInGroup > ConColor.Yellow)
            {
                level = _player.LevelToUse + 1;

                for (int i = level; i < 51; i++)
                {
                    // Upwards loop. Continue until we find the highest level matching this color.
                    ConColor color = CharacterConLevelGrid.GetConColor(CharacterConLevelGrid.GetConLevel(_player.LevelToUse, i));

                    if (color == conColorForHighestLevelPlayerInGroup)
                        level = i;
                    else if (color > conColorForHighestLevelPlayerInGroup)
                        break;
                }
            }
            else if (conColorForHighestLevelPlayerInGroup is ConColor.Yellow)
                level = _player.LevelToUse;

            if (_player.XPLogState is eXPLogState.Verbose)
                _player.Out.SendMessage($"Base XP set to match the one of a level {level} NPC", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (AbstractServerRules.UsesBolsteredFallbackProtection(_player))
            {
                //We really shouldn't go lower than here when bolstered, I don't think we will - i';m returning 1 xp just incase.
                string logMsg = $"AwardPlayerOnNPCKill bolstered returning 1 experience; fix me highestLevel: {highestLevel}\n";
                if (_player.Group == null)
                {
                    logMsg += $"noGroup, realPlayer {_player.Level} conColorForHighest{conColorForHighestLevelPlayerInGroup}";
                } else
                {
                    logMsg += $"groupMembers {_player.Group.MemberCount}, conColorForHighest{conColorForHighestLevelPlayerInGroup}\n";
                    foreach (var member in _player.Group.GetMembersInTheGroup())
                    {
                        logMsg += $"{member.Name} level {member.Level}";
                    }

                }
                log.Info(logMsg);
                return 1;
            }
            // If level is still 0 here, something might have gone wrong or the player's level is very low.
            return GroupExperienceScaling.Scale(_npc.GetExperienceValueForLevel(level), memberCount, Properties.GROUP_XP_SCALING);
        }

        private long CalculateXpChargeBonus()
        {
            if (!_xpChargeReserved)
                return 0;

            int recipientCount = Math.Max(1, _entityStats.Count);
            long yellowExperience = GameServer.ServerRules.GetExperienceForLiving(_player.LevelToUse);
            double xpRate = 1.0;

            if (_player.Level > 4)
                xpRate = _player.CurrentRegion.IsRvR || _player.CurrentZone.IsRvR ? Properties.RvR_XP_RATE : Properties.XP_RATE;

            return XpChargeRewardCalculator.Calculate(
                yellowExperience,
                recipientCount,
                _damagePercent,
                _xpCap,
                _downlevelXpPenaltyPercent,
                0,
                xpRate,
                Properties.GROUP_XP_SCALING);
        }

        private long CalculateXpCap()
        {
            /*
                * http://support.darkageofcamelot.com/kb/article.php?id=438
                *
                * Experience clamps have been raised from 1.1x a same level kill to 1.25x a same level kill.
                * This change has two effects: it will allow lower level players in a group to gain more experience faster (15% faster),
                * and it will also let higher level players (the 35-50s who tend to hit this clamp more often) to gain experience faster.
                */

            long xpCap = GameServer.ServerRules.GetExperienceForLiving(_player.Level);
            return (long) (xpCap * Properties.XP_CAP_PERCENT / 100.0 * _npc.ExceedXPCapAmount);
        }

        private long CalculateCampBonus(out double campBonusPerc)
        {
            // 1.49 http://news-daoc.goa.com/view_patchnote_archive.php?id_article=2478
            // "Camp bonuses have been substantially upped in dungeons. Now camp bonuses in dungeons are, on average, 20% higher than outside camp bonuses."
            // Average outside max camp bonus is somewhere between 50 and 60%.
            double fullCampBonus = _npc.CurrentZone.IsDungeon ? Properties.MAX_DUNGEON_CAMP_BONUS : Properties.MAX_CAMP_BONUS;

            if (GameLoop.GameLoopTime - _npc.SpawnTick > CampRestThreshold) // Spawn of this NPC has rested long enough -> full camp bonus.
            {
                campBonusPerc = fullCampBonus;
                _npc.CampBonus = 0.98;
            }
            else
                campBonusPerc = fullCampBonus * _npc.CampBonus;

            return (long) (_baseXpReward * Math.Max(0, campBonusPerc));
        }

        public static int GetCampPenaltyPercent(bool campRested, double campBonus, int maxPenaltyPercent)
        {
            if (maxPenaltyPercent <= 0)
                return 0;

            double freshness = campRested ? 0.98 : Math.Clamp(campBonus, 0, 1);
            return (int) Math.Round(maxPenaltyPercent * (1 - freshness), MidpointRounding.AwayFromZero);
        }

        private int CalculateDownlevelXpPenaltyPercent()
        {
            bool downleveled = _isGrouped ? _player.Group.HasActiveDownlevelMember() : _player.IsActivelyDownleveled;

            if (!downleveled)
                return 0;

            bool campRested = GameLoop.GameLoopTime - _npc.SpawnTick > CampRestThreshold;
            return GetCampPenaltyPercent(campRested, _npc.CampBonus, Properties.DOWNLEVEL_CAMP_XP_PENALTY_MAX);
        }

        private long CalculateGroupBonus(out double groupBonusPerc)
        {
            groupBonusPerc = 0;
            Group playerGroup = _player.Group;
            if (playerGroup == null || playerGroup.MemberCount <= 1)
            {
                groupBonusPerc = Properties.SOLO_XP_BONUS;
                return (long)(_baseXpReward * groupBonusPerc);
            }

            if (!_groupStats.ContainsKey(playerGroup))
            {
                return 0;
            }

            GameNPC npc = _npc;
            var uniqueClassCount = npc.XPGainers.Keys
                .OfType<GamePlayer>()
                .Where(player =>
                    player.Group == playerGroup &&
                    player.ObjectState is GameObject.eObjectState.Active &&
                    player.IsWithinRadius(npc, WorldMgr.MAX_EXPFORKILL_DISTANCE))
                .Select(p => p.CharacterClass.ID)
                .Distinct()
                .Count();

            groupBonusPerc = uniqueClassCount * Properties.UNIQUE_CLASS_XP_BONUS;
            return (long) (_baseXpReward * groupBonusPerc);
        }

        private long CalculateGuildBonus(out double guildBonusPerc)
        {
            guildBonusPerc = 0;
            if (_player.Guild == null || _player.Guild.BonusType is not Guild.eBonusType.Experience)
                return 0;

            guildBonusPerc = Properties.GUILD_BUFF_XP * 0.01;
            return (long) (_baseXpReward * guildBonusPerc);
        }

        private long CalculateBafBonus(out double bafBonusPerc)
        {
            bafBonusPerc = 0;
            if (_npc.Brain is not StandardMobBrain brain)
                return 0;

            bafBonusPerc = brain.BafAddCount * 0.075;
            return (long) (_baseXpReward * bafBonusPerc);
        }

        private void ShowXpStatsToPlayer()
        {
            if (_player == null || (_player.XPLogState is not eXPLogState.On && _player.XPLogState is not eXPLogState.Verbose))
                return;

            System.Globalization.NumberFormatInfo format = System.Globalization.NumberFormatInfo.InvariantInfo;

            _player.Out.SendMessage($"Base XP: {_baseXpReward.ToString("N0", format)} | Solo Cap : {_xpCap.ToString("N0", format)} | %Cap: {(double) _baseXpReward / _xpCap * 100:0.##}%", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (_outpostBonus > 0 && _player.XPLogState is eXPLogState.On)
                _player.Out.SendMessage($"Zone/keep bonuses: +{_outpostBonus.ToString("N0", format)} XP ({_zoneXpBreakdown.TotalPercent}%)", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (_player.XPLogState is eXPLogState.Verbose)
            {
                long xpNeededForLevel = _player.ExperienceForNextLevel - _player.ExperienceForCurrentLevel;
                double levelPercent = (double) (_player.Experience + _totalReward - _player.ExperienceForCurrentLevel) / xpNeededForLevel * 100.0;
                double campPercent = (double) _campBonus / _baseXpReward * 100.0;
                double groupPercent = (double) _groupBonus / _baseXpReward * 100.0;
                double guildPercent = (double) _guildBonus / _baseXpReward * 100.0;
                double bafPercent = (double) _bafBonus / _baseXpReward * 100.0;
                double outpostPercent = (double) _outpostBonus / _baseXpReward * 100.0;

                _player.Out.SendMessage($"XP needed: {xpNeededForLevel.ToString("N0", format)} | {levelPercent:0.##}% done with current level", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                _player.Out.SendMessage($"# of kills needed to level at this rate: {(double) (_player.ExperienceForNextLevel - _player.Experience) / _totalReward:0.##}", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                if (_modifiedByDamage && _damagePercent < 1.0)
                    _player.Out.SendMessage($"Damage inflicted: {_damagePercent * 100:0.##}%", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                if (_downlevelXpPenaltyPercent > 0)
                    _player.Out.SendMessage($"Downlevel camp penalty: -{_downlevelXpPenaltyPercent}%", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                if (_campBonus > 0)
                    _player.Out.SendMessage($"Camp: {_campBonus.ToString("N0", format)} | {campPercent:0.##}% bonus", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                if (_xpChargeBonus > 0)
                    _player.Out.SendMessage($"XP charge: {_xpChargeBonus.ToString("N0", format)} bonus", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                if (_groupBonus > 0)
                    _player.Out.SendMessage($"Group: {_groupBonus.ToString("N0", format)} | {groupPercent:0.##}% bonus", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                if (_guildBonus > 0)
                    _player.Out.SendMessage($"Guild: {_guildBonus.ToString("N0", format)} | {guildPercent:0.##}% bonus", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                if (bafPercent > 0)
                    _player.Out.SendMessage($"BaF: {_bafBonus.ToString("N0", format)} | {bafPercent:0.##}% bonus", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                if (_outpostBonus > 0)
                    _player.Out.SendMessage($"Zone/keep bonus: {_outpostBonus.ToString("N0", format)} | {outpostPercent:0.##}% total ({_zoneXpBreakdown.GetSourceSummary()})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
    }
}
