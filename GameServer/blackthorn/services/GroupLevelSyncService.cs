using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Keeps every member of a group downleveled to the group's lowest real level while the leader has sync enabled.
    /// Raising a member's sync level is safe and applied instantly; lowering it inflates the XP of anything already
    /// engaged, so it is gated behind the same out of combat rules as a manual /downlevel and retried until eligible.
    /// </summary>
    public class GroupLevelSync
    {
        private const int RETRY_INTERVAL = 5000;

        private readonly Group _group;
        private readonly HashSet<GamePlayer> _pendingMembers = new();
        private RetryTimer _retryTimer;

        public GroupLevelSync(Group group)
        {
            _group = group;
        }

        public bool Enabled { get; private set; }

        public void Enable(GamePlayer leader)
        {
            if (Enabled)
                return;

            Enabled = true;

            List<GamePlayer> members = _group.GetPlayersInTheGroup();
            byte target = GroupLevelSyncPolicy.ComputeSyncTargetLevel(members.Select(static groupMember => groupMember.Level));
            GamePlayer lowestMember = null;

            foreach (GamePlayer member in members)
            {
                if (lowestMember == null || member.Level < lowestMember.Level)
                    lowestMember = member;

                if (!member.GainXPPreference)
                    member.Out.SendMessage("XP gain is enabled while group level sync is active. Your /xp off setting will apply again afterwards.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
            }

            if (target > 0)
                _group.SendMessageToGroupMembers($"{leader.Name} enabled group level sync. Members are synced down to level {target} ({lowestMember.Name}).", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
            else
                _group.SendMessageToGroupMembers($"{leader.Name} enabled group level sync. It will apply once the group has more than one member.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);

            Recompute();
        }

        public void Disable()
        {
            if (!Enabled)
                return;

            Enabled = false;
            Stop();

            foreach (GamePlayer member in _group.GetPlayersInTheGroup())
            {
                // A member a dungeon objective holds keeps the level it holds them at.
                if (member is BTPlayer { HeldDownLevel: > 0 })
                    continue;

                DownLevelExitGuard.EndWhenDisengaged(member);
            }

            _group.SendMessageToGroupMembers("Group level sync disabled.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
        }

        public void Stop()
        {
            _retryTimer?.Stop();
            _retryTimer = null;
            _pendingMembers.Clear();
        }

        public void Recompute()
        {
            if (!Enabled)
                return;

            List<GamePlayer> members = _group.GetPlayersInTheGroup();
            byte target = GroupLevelSyncPolicy.ComputeSyncTargetLevel(members.Select(static groupMember => groupMember.Level));

            if (_pendingMembers.Count > 0)
            {
                // A disconnect can race the group removal callback. Do not let
                // the retry timer keep a departed player (and its whole graph)
                // alive until the group is disbanded.
                _pendingMembers.RemoveWhere(pending => pending.Group != _group ||
                    pending.ObjectState is not GameObject.eObjectState.Active ||
                    !members.Contains(pending));
            }

            foreach (GamePlayer member in members)
            {
                // A member a dungeon objective holds keeps the level it holds them at, and falls
                // back into the sync when it lets them go.
                if (member is BTPlayer { HeldDownLevel: > 0 })
                {
                    _pendingMembers.Remove(member);
                    continue;
                }

                // A hardcore run is never synced down; any sync level it still has is removed.
                byte memberTarget = DownLevelActivationPolicy.IsHardcoreRun(member)
                    ? (byte) 0
                    : GroupLevelSyncPolicy.GetMemberTarget(member.Level, target);
                DownLevelECSEffect effect = EffectListService.GetEffectOnTarget(member, eEffect.DownLevel) as DownLevelECSEffect;
                byte current = effect == null ? (byte) 0 : member.DownLevelTo;

                GroupLevelSyncPolicy.SyncAdjustment adjustment = GroupLevelSyncPolicy.Classify(current, memberTarget);

                // Raising or removing a member's downlevel mid fight would lift a nearly dead
                // character to a higher level, so it waits until nothing is fighting them.
                if (adjustment is GroupLevelSyncPolicy.SyncAdjustment.Remove or GroupLevelSyncPolicy.SyncAdjustment.Rising &&
                    member.IsAlive && DownLevelExitGuard.IsEngaged(member))
                {
                    MarkPending(member, memberTarget == 0
                        ? "You will return to your own level once nothing is fighting you."
                        : $"Your sync level will rise to {memberTarget} once nothing is fighting you.");
                    continue;
                }

                switch (adjustment)
                {
                    case GroupLevelSyncPolicy.SyncAdjustment.Remove:
                    {
                        effect.End();
                        member.DownLevelTo = 0;
                        break;
                    }
                    case GroupLevelSyncPolicy.SyncAdjustment.Rising:
                    {
                        member.DownLevelTo = memberTarget;
                        effect.RecalculateBonuses();
                        member.Out.SendMessage($"Your group's sync level has risen to {memberTarget}.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                        break;
                    }
                    case GroupLevelSyncPolicy.SyncAdjustment.Falling:
                    {
                        if (!member.IsAlive || DownLevelExitGuard.IsEngaged(member))
                        {
                            MarkPending(member, memberTarget);
                            continue;
                        }

                        ResetDamagedPulls(member);
                        member.CancelBolsterSensitiveBuffs();

                        if (member is BTPlayer btPlayer)
                            btPlayer.CleanupPreBolsterEffects();

                        if (member.ControlledBrain != null)
                            member.CommandNpcRelease(true);

                        member.DownLevelTo = memberTarget;
                        effect.RecalculateBonuses(resetSpellHighWaterMarks: true);
                        member.Out.SendMessage($"Your group's sync level has dropped to {memberTarget}.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                        break;
                    }
                    case GroupLevelSyncPolicy.SyncAdjustment.FreshActivation:
                    {
                        if (member is not BTPlayer btPlayer)
                            continue;

                        if (!member.IsAlive ||
                            member.IsCasting ||
                            member.BolsterType is not EBolsterType.None ||
                            DownLevelExitGuard.IsEngaged(member, DownLevelActivationPolicy.InitialActivationCombatLockoutMilliseconds))
                        {
                            MarkPending(member, memberTarget);
                            continue;
                        }

                        List<GameNPC> nearbyNpcs = member.GetNPCsInRadius(50000).ToList();
                        ResetDamagedPulls(member, nearbyNpcs);

                        member.EffectList.CancelAll();

                        if (member.ControlledBrain != null)
                            member.CommandNpcRelease(true);

                        foreach (GameNPC npc in nearbyNpcs)
                        {
                            if (npc.Brain is ControlledMobBrain brain && brain.GetPlayerOwner() == member)
                                npc.Die(npc);
                        }

                        member.DownLevelTo = memberTarget;
                        btPlayer.StartDownLevelEffect();
                        member.Out.SendMessage($"You have been synced down to level {memberTarget}.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                        break;
                    }
                }

                _pendingMembers.Remove(member);
            }

            UpdateRetryTimer();
        }

        private void MarkPending(GamePlayer member, byte memberTarget) =>
            MarkPending(member, $"You will sync down to level {memberTarget} once eligible (out of combat).");

        private void MarkPending(GamePlayer member, string message)
        {
            if (_pendingMembers.Add(member))
                member.Out.SendMessage(message, eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
        }

        private void UpdateRetryTimer()
        {
            if (Enabled && _pendingMembers.Count > 0)
            {
                _retryTimer ??= new RetryTimer(this);

                if (!_retryTimer.IsAlive)
                    _retryTimer.Start(RETRY_INTERVAL);
            }
            else
                _retryTimer?.Stop();
        }

        public static void ResetDamagedPulls(GamePlayer player)
        {
            ResetDamagedPulls(player, player.GetNPCsInRadius(50000).ToList());
        }

        public static void ResetDamagedPulls(GamePlayer player, List<GameNPC> nearbyNpcs)
        {
            HashSet<GameLiving> playerAndPets = new() { player };

            foreach (GameNPC npc in nearbyNpcs)
            {
                if (npc.Brain is IControlledBrain controlledBrain && controlledBrain.GetPlayerOwner() == player)
                    playerAndPets.Add(npc);
            }

            foreach (GameNPC npc in nearbyNpcs)
            {
                if (!npc.IsAlive || playerAndPets.Contains(npc))
                    continue;

                bool hasDamageCredit;
                lock (npc.XpGainersLock)
                {
                    hasDamageCredit = npc.XPGainers.Any(pair => pair.Value > 0 && playerAndPets.Contains(pair.Key));
                }

                bool hasAggro = npc.Brain is StandardMobBrain brain &&
                    playerAndPets.Any(brain.IsInAggroList);

                if (!hasDamageCredit && !hasAggro)
                    continue;

                npc.EffectList.CancelAll();
                npc.effectListComponent.CancelAll();

                npc.ClearXPGainers();

                npc.Health = npc.MaxHealth;
                npc.Mana = npc.MaxMana;
                npc.Endurance = npc.MaxEndurance;

                if (npc.Brain is StandardMobBrain standardBrain)
                {
                    standardBrain.Disengage();
                    standardBrain.FSM.SetCurrentState(eFSMStateType.RETURN_TO_SPAWN);
                }
            }
        }

        private class RetryTimer : ECSGameTimerWrapperBase
        {
            private readonly GroupLevelSync _levelSync;

            public RetryTimer(GroupLevelSync levelSync) : base(null)
            {
                _levelSync = levelSync;
            }

            protected override int OnTick(ECSGameTimer timer)
            {
                _levelSync.Recompute();

                if (!_levelSync.Enabled || _levelSync._pendingMembers.Count == 0 || _levelSync._group.MemberCount == 0)
                    return 0;

                return RETRY_INTERVAL;
            }
        }
    }
}
