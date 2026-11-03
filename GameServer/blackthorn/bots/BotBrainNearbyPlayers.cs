namespace DOL.GS.Bots
{
    public sealed partial class BotBrain
    {
        private long _nextNearbyThreatScan;
        private GameLiving _nearbyPlayerThreat;
        private long _nextNearbyHealScan;

        private bool IsNearbyFriendlyPlayer(GamePlayer player) => player != null && player != _bot
            && player.IsAlive && player.ObjectState == GameObject.eObjectState.Active
            && player.CurrentRegion == _bot.CurrentRegion && player.Realm == _bot.Realm
            && player.IsWithinRadius(_bot, ThreatScanRadius)
            && GameServer.ServerRules.IsAllowedToHelp(_bot, player, true);

        private bool IsDefendingNearbyPlayer(GameLiving attacker) => Party != null
            && attacker != null && (attacker.InCombat || attacker.attackComponent.AttackState || attacker.IsCasting)
            && attacker.TargetObject is GamePlayer victim
            && !(victim is BotPlayer member && member.Party == Party) && IsNearbyFriendlyPlayer(victim);

        private GameLiving FindNearbyPlayerThreat(GamePlayer owner)
        {
            if (Party == null)
                return null;
            if (IsDefendingNearbyPlayer(_nearbyPlayerThreat) && !_nearbyPlayerThreat.IsMezzed
                && IsValidTarget(_nearbyPlayerThreat, owner))
                return _nearbyPlayerThreat;
            _nearbyPlayerThreat = null;
            long now = GameLoop.GameLoopTime;
            if (now < _nextNearbyThreatScan)
                return null;
            _nextNearbyThreatScan = now + 1000;

            double nearest = double.MaxValue;
            foreach (GameNPC npc in _bot.GetNPCsInRadius(ThreatScanRadius))
            {
                if (!IsDefendingNearbyPlayer(npc) || npc.IsMezzed || !IsValidTarget(npc, owner)
                    || Party.IsBeingBroughtBack(npc))
                    continue;
                double distance = _bot.GetDistanceTo(npc);
                if (distance < nearest)
                {
                    nearest = distance;
                    _nearbyPlayerThreat = npc;
                }
            }
            return _nearbyPlayerThreat;
        }

        // Group care and combat have already had their turn. Spare heals go to nearby allies,
        // using realm-targeted spells only: self/group heals cannot heal a stranger.
        private bool TryHealNearbyPlayer()
        {
            if (Party == null || Fighting || _bot.IsCasting || _bot.attackComponent.AttackState || _heals.Count == 0)
                return false;

            long now = GameLoop.GameLoopTime;
            if (now < _nextNearbyHealScan)
                return false;
            _nextNearbyHealScan = now + 1000;

            GamePlayer patient = null;
            (Spell Spell, SpellLine Line)? heal = null;
            foreach (GamePlayer player in _bot.GetPlayersInRadius(ThreatScanRadius))
            {
                if (!IsNearbyFriendlyPlayer(player) || player.HealthPercent >= OutOfCombatHealPercent
                    || (patient != null && player.HealthPercent >= patient.HealthPercent))
                    continue;
                foreach ((Spell spell, SpellLine line) in _heals)
                {
                    if (spell.Target != eSpellTarget.REALM || !CanAfford(spell)
                        || !_bot.IsWithinRadius(player, System.Math.Max(1, spell.Range - 50)))
                        continue;
                    patient = player;
                    heal = (spell, line);
                    break;
                }
            }
            if (patient == null || heal == null)
                return false;

            StopMoving();
            LastHealInfo = $"healing nearby {patient.Name} ({patient.HealthPercent}%) with {heal.Value.Spell.Name}";
            Cast(heal.Value.Spell, heal.Value.Line, patient);
            return true;
        }
    }
}
