using System;
using System.Collections.Generic;
using System.Reflection;
using Blackthorn.GS;
using Blackthorn.GS.Tasks;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.Commands;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Logging;
using DOL.GS.ServerRules;
using static DOL.GS.ServerRules.IServerRules;

namespace DOL.GS
{
    public ref struct PlayerKillRewardProcessor
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private readonly GamePlayer _playerToAward;
        private readonly GameObject _killer;
        private readonly GamePlayer _killedPlayer;
        private readonly EntityCountTotalDamagePair _entityStats;
        private readonly double _playerTotalDamageReceived;
        private readonly Dictionary<Group, EntityCountTotalDamagePair> _groupCountAndDamage;
        private readonly Dictionary<GamePlayer, EntityCountTotalDamagePair> _playerCountAndDamage;
        private readonly long _stolenBountyDividend;

        public PlayerKillRewardProcessor(
            GamePlayer playerToAward,
            GameObject killer,
            GamePlayer killedPlayer,
            EntityCountTotalDamagePair entityStats,
            double playerTotalDamageReceived,
            Dictionary<Group, EntityCountTotalDamagePair> groupCountAndDamage,
            Dictionary<GamePlayer, EntityCountTotalDamagePair> playerCountAndDamage,
            long stolenBountyDividend)
        {
            _playerToAward = playerToAward;
            _killer = killer;
            _killedPlayer = killedPlayer;
            _entityStats = entityStats;
            _playerTotalDamageReceived = playerTotalDamageReceived;
            _groupCountAndDamage = groupCountAndDamage;
            _playerCountAndDamage = playerCountAndDamage;
            _stolenBountyDividend = stolenBountyDividend;
        }

        public void ProcessRewards(out bool isWorthAnything, out int realmPointsEarned)
        {
            isWorthAnything = _killedPlayer.DeathTime + Properties.RP_WORTH_SECONDS <= _killedPlayer.PlayedTime;
            int conLevel = CharacterConLevelGrid.GetConLevel(_playerToAward.LevelToUse, _killedPlayer.LevelToUse);
            if (CharacterConLevelGrid.GetConColor(conLevel) == ConColor.Grey)
                isWorthAnything = false;

            double damagePercent = CalculateDamagePercent();
            realmPointsEarned = 0;

            if (isWorthAnything)
            {
                int entityCount = _entityStats.Count;

                // Answered before anything is paid and recorded after, so both rewards see the same
                // answer and a kill worth nothing never spends the enemy.
                bool isFirstKill = RvRFirstKillPolicy.IsFirstKill(_playerToAward, _killedPlayer);

                // Calculate base rewards.
                ProcessBlackthornKillHooks();

                int baseRpReward = _killedPlayer.RealmPointsValue / entityCount;
                int baseBpReward = (!Properties.ALLOW_BPS_IN_BGS && _killedPlayer.CurrentZone.IsBG ? 0 : _killedPlayer.BountyPointsValue) / entityCount;
                long baseXpReward = PlayerKillRewardMath.CalculateBaseExperience(
                    _killedPlayer.ExperienceValue,
                    _killer is GamePlayer killerPlayer ? killerPlayer.ExperienceValue : 0,
                    entityCount,
                    _killedPlayer.Bolstered,
                    _killer is GamePlayer);
                bool killerIsBolsteredBtPlayer = _killer is BTPlayer { Bolstered: true };
                long baseMoneyReward = PlayerKillRewardMath.CalculateBaseMoney(
                    _killedPlayer.MoneyValue,
                    killerIsBolsteredBtPlayer ? GamePlayer.GetMoneyValue(Math.Min(35, ((BTPlayer) _killer).Level + 5)) : 0,
                    entityCount,
                    killerIsBolsteredBtPlayer);

                if (_killedPlayer is FakePlayer)
                {
                    // Autonomous bots are PvP opponents; retain their normal RP value.
                    if (_killedPlayer is not Bots.BotPlayer { IsAutonomous: true })
                        baseRpReward = 0;
                    baseBpReward = 0;
                    baseXpReward = 0;
                }

                int stolenBounty = PlayerKillRewardMath.CalculateStolenBounty(_stolenBountyDividend, _playerCountAndDamage.Count, damagePercent);
                if (stolenBounty > 0)
                {
                    string message = _stolenBountyDividend > 2500
                        ? $"You get an additional {stolenBounty} bounty points for killing notorious realm enemy {_killedPlayer.Name}!"
                        : $"You get an additional {stolenBounty} bounty points for killing realm enemy {_killedPlayer.Name}!";
                    _playerToAward.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    baseBpReward += stolenBounty;
                }

                ApplyThidrankiRewardReduction(ref baseRpReward, ref baseXpReward, ref baseMoneyReward);
                KeepSiegeService.OnPlayerKilled(_playerToAward, _killedPlayer, baseRpReward);

                // Apply caps.
                baseRpReward = Math.Min(baseRpReward, CalculateRpCap());
                baseBpReward = Math.Min(baseBpReward, CalculateBpCap());
                baseXpReward = Math.Min(baseXpReward, CalculateXpCap());
                baseMoneyReward = Math.Min(baseMoneyReward, CalculateMoneyCap());

                // Reward player.
                realmPointsEarned = RewardRealmPoints(baseRpReward, damagePercent, isFirstKill);
                RewardBountyPoints(baseBpReward, damagePercent);
                RewardExperience(baseXpReward, damagePercent, isFirstKill);
                RewardMoney(baseMoneyReward, damagePercent);

                if (isFirstKill)
                    RvRFirstKillPolicy.RecordKill(_playerToAward, _killedPlayer);
            }
            else
                SendNotWorthRewardMessage();

            // Update stats.
            ProcessPlayerToAwardStats(realmPointsEarned, damagePercent);
            ProcessBlackthornPlayerProgress();
        }

        private void ApplyThidrankiRewardReduction(ref int realmPoints, ref long experience, ref long money)
        {
            bool isThidrankiKill = _playerToAward.CurrentZone?.ID == PlayerKillRewardMath.ThidrankiZoneId
                || _killedPlayer.CurrentZone?.ID == PlayerKillRewardMath.ThidrankiZoneId;
            PlayerKillRewardMath.ApplyThidrankiReduction(ref realmPoints, ref experience, ref money, isThidrankiKill);
        }

        private double CalculateDamagePercent()
        {
            double damagePercent = PlayerKillRewardMath.CalculateDamagePercent(_entityStats.Damage, _playerTotalDamageReceived);

            if (_entityStats.Damage > _playerTotalDamageReceived)
            {
                if (log.IsErrorEnabled)
                    log.Error($"{nameof(damagePercent)} was superior to 1 ({_entityStats.Damage} / {_playerTotalDamageReceived})");
            }

            return damagePercent;
        }

        private int CalculateRpCap()
        {
            return _playerToAward.RealmPointsValue * 2;
        }

        private int CalculateBpCap()
        {
            return _playerToAward.BountyPointsValue * 2;
        }

        private long CalculateXpCap()
        {
            return _playerToAward.ExperienceValue * Properties.XP_PVP_CAP_PERCENT / 100;
        }

        private long CalculateMoneyCap()
        {
            return _playerToAward.MoneyValue * 2;
        }

        private int RewardRealmPoints(int baseRpReward, double damagePercent, bool isFirstKill)
        {
            int realmPoints = (int) (baseRpReward * damagePercent);
            DbBattleground battleground = GameServer.KeepManager.GetBattleground(_playerToAward.CurrentRegionID);

            // Only award RPs if the player is under the battleground's cap.
            if (battleground == null || (_playerToAward.RealmLevel < battleground.MaxRealmLevel))
                realmPoints = (int) (realmPoints * (1.0 + 2.0 * (_killedPlayer.RealmLevel - _playerToAward.RealmLevel) / 900.0));

            realmPoints += CalculateGroupBonus(realmPoints);

            // Realm standing can add to realm points earned from player kills only, so it is applied
            // here rather than in GainRealmPoints where every other source would pick it up too.
            // It lands after the damage share and the group bonus, so it lifts what this player is
            // actually paid rather than the pot everyone divides.
            realmPoints = (int) (realmPoints * RvRFirstKillPolicy.GetRealmPointMultiplier(_playerToAward, isFirstKill));

            // Flagged share eligible so Realm Point Sharing can divert part of it. Only an enemy
            // player kill is ever shared, and this is the one place one is paid.
            if (realmPoints > 0)
                _playerToAward.GainRealmPoints(amount: realmPoints, modify: true, sendMessage: true, notify: true, options: ERealmPointGainOptions.ShareEligible);

            return realmPoints;
        }

        private int CalculateGroupBonus(int realmPoints)
        {
            if (_playerToAward.Group == null || !_groupCountAndDamage.TryGetValue(_playerToAward.Group, out EntityCountTotalDamagePair value))
                return 0;

            return PlayerKillRewardMath.CalculateGroupRealmPointBonus(realmPoints, value.Count);
        }

        private void RewardBountyPoints(int baseBpReward, double damagePercent)
        {
            int bountyPoints = (int) (baseBpReward * damagePercent);

            if (bountyPoints > 0)
                _playerToAward.GainBountyPoints(bountyPoints);
        }

        private void RewardExperience(long baseXpReward, double damagePercent, bool isFirstKill)
        {
            long experience = (long) (baseXpReward * damagePercent);
            long zoneXpBonus = ZoneBonus.GetPlayerXPBonusAmount(_playerToAward, experience, out ZoneXpBonusBreakdown zoneXpBreakdown);
            experience += zoneXpBonus;

            if (zoneXpBonus > 0 && _playerToAward.XPLogState is not eXPLogState.Off)
            {
                string detail = _playerToAward.XPLogState is eXPLogState.Verbose
                    ? $" ({zoneXpBreakdown.GetSourceSummary()})"
                    : "";
                _playerToAward.Out.SendMessage($"Zone/keep bonuses: +{zoneXpBonus:N0} XP ({zoneXpBreakdown.TotalPercent}%){detail}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            if (experience > 0)
                _playerToAward.GainExperience(eXPSource.Player, experience);

            // The enemy counts as an unnamed monster of their own level, and the bonus is worked out
            // from this player's own share of the kill rather than the whole pot.
            if (isFirstKill)
            {
                FirstKillRewards.Award(
                    _playerToAward,
                    _killedPlayer,
                    FirstKillRewards.GetExperienceBonus(
                        player: _playerToAward,
                        experienceEarned: experience,
                        isNamed: false,
                        victimLevel: _killedPlayer.Level));
            }
        }

        private void RewardMoney(long baseMoneyReward, double damagePercent)
        {
            long money = (long) (baseMoneyReward * damagePercent);

            if (money > 0)
            {
                _playerToAward.AddMoney(EMoneySource.PlayerKill, money, "You receive {0}");
                InventoryLogging.LogInventoryAction(_killedPlayer, _playerToAward, eInventoryActionType.Other, money);
            }
        }

        private void ProcessPlayerToAwardStats(int realmPointsEarned, double damagePercent)
        {
            GameObject killerToUse = _killer is GameNPC petKiller && petKiller.Brain is IControlledBrain petKillerBrain ? petKillerBrain.GetPlayerOwner() : _killer;
            _playerToAward.UpdateKillStatsOnPlayerKill(_killedPlayer.Realm, _playerToAward == killerToUse, damagePercent >= 1.0 && _entityStats.Count == 1, realmPointsEarned);
        }

        private void SendNotWorthRewardMessage()
        {
            _playerToAward.Out.SendMessage($"{_killedPlayer.Name} has been killed recently and is worth no realm points!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            _playerToAward.Out.SendMessage($"{_killedPlayer.Name} has been killed recently and is worth no experience!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private void ProcessBlackthornKillHooks()
        {
            if (_playerToAward is BTPlayer btPlayer && _killedPlayer.ReleaseType != eReleaseType.Duel)
            {
                QualityAssessmentService.HandleMobKill(btPlayer, _killedPlayer);
                ItemExtractionService.HandleMobKill(btPlayer, _killedPlayer);
                if (btPlayer.CurrentZone.ID == PlayerKillRewardMath.ThidrankiZoneId)
                    ThidrankiParticipationService.PlayerKillsPlayer(btPlayer);
                else if (btPlayer.CurrentZone.IsRvR && !btPlayer.CurrentZone.IsBG)
                    FrontierParticipationService.PlayerKillsPlayer(btPlayer, _killedPlayer as BTPlayer);
            }

            if (_killer is not GamePlayer killerPlayer)
                return;

            var killerUnit = ContenderHuntState.GetBountyForContender(killerPlayer);
            var deadUnit = ContenderHuntState.GetBountyForContender(_killedPlayer);

            if (killerUnit?.PreyUnit?.Contains(_killedPlayer) == true)
                ContenderEngagement.ContenderKillsPrey(killerUnit, killerPlayer, _killedPlayer);
            else if (deadUnit?.PreyUnit?.Contains(killerPlayer) == true)
                ContenderEngagement.PreyKillsContender(deadUnit, killerPlayer, _killedPlayer);
        }

        private void ProcessBlackthornPlayerProgress()
        {
            if (_playerToAward is not BTPlayer btPlayer)
                return;

            btPlayer.OnDoAction(EPlayerAction.KillPlayer, new EnemyKilledEventArgs(_killedPlayer));

            if (_killer is GamePlayer)
                MobTypeTaskHandler.ProcessRvRTask(btPlayer, _killedPlayer);
        }
    }
}
