using System;
using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public class MoranTheMighty : GameEpicBoss
    {
        public MoranTheMighty()
            : base()
        {
        }
        

        public override int GetResist(eDamageType damageType)
        {
            switch (damageType)
            {
                case eDamageType.Slash: return 20; // dmg reduction for melee dmg
                case eDamageType.Crush: return 20; // dmg reduction for melee dmg
                case eDamageType.Thrust: return 20; // dmg reduction for melee dmg
                default: return 30; // dmg reduction for rest resists
            }
        }
        public override double GetArmorAF(eArmorSlot slot)
        {
            return 350;
        }
        public override double GetArmorAbsorb(eArmorSlot slot)
        {
            // 85% ABS is cap.
            return 0.20;
        }
        public override int MaxHealth
        {
            get { return 40000; }
        }
        public override int MeleeAttackRange => 450;
        public override bool HasAbility(string keyName)
        {
            if (IsAlive && keyName == GS.Abilities.CCImmunity)
                return true;

            return base.HasAbility(keyName);
        }
        
        public override bool AddToWorld()
        {
            INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(770024);
            LoadTemplate(npcTemplate);

            // giant
            BodyType = 5;
            Race = 2004;
            Size = 230;

            TetherRange = 4500;

            Faction = FactionMgr.GetFactionByID(31);
            RespawnInterval = ServerProperties.Properties.SET_EPIC_GAME_ENCOUNTER_RESPAWNINTERVAL * 60000;//1min is 60000 miliseconds

            MoranBrain sBrain = new MoranBrain();
            SetOwnBrain(sBrain);
            base.AddToWorld();
            return true;
        }
    }
}

namespace DOL.AI.Brain
{
    public class MoranBrain : StandardMobBrain
    {
        private const int GustCooldownMinimumMilliseconds = 35000;
        private const int GustCooldownMaximumMilliseconds = 45000;
        private const int GustPreparationMilliseconds = 2000;
        private const int NearbyCampPullLimit = 3;

        private bool _gustReady = true;
        private bool _gustInProgress;
        private GamePlayer _gustTarget;
        
        public MoranBrain()
            : base()
        {
            AggroLevel = 100;
            AggroRange = 500;
        }

        public void BroadcastMessage(String message)
        {
            foreach (GamePlayer player in Body.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                player.Out.SendMessage(message, eChatType.CT_Broadcast, eChatLoc.CL_SystemWindow);
            }
        }

        public override void Think()
        {
            if (!Body.InCombatInLast(60 * 1000) && Body.InCombatInLast(65 * 1000))
            {
                Body.Health = Body.MaxHealth;
                Body.ReturnToSpawnPoint(NpcMovementComponent.DEFAULT_WALK_SPEED);
                ResetEncounter();
            }

            if (HasAggro && Body.InCombat && Body.TargetObject != null)
            {
                TryPrepareGust();
            }
            else
            {
                ResetEncounter();
            }

            base.Think();
        }

        private void TryPrepareGust()
        {
            if (!_gustReady || _gustInProgress || Body.HealthPercent > 50)
                return;

            List<GamePlayer> candidates = new List<GamePlayer>();
            foreach (GamePlayer player in Body.GetPlayersInRadius(2000))
            {
                if (player.IsAlive && player != Body.TargetObject)
                    candidates.Add(player);
            }

            if (candidates.Count == 0)
                return;

            _gustTarget = candidates[Util.Random(0, candidates.Count - 1)];
            _gustReady = false;
            _gustInProgress = true;
            BroadcastMessage($"{Body.Name} gathers the wind around {_gustTarget.Name}!");
            new ECSGameTimer(Body, new ECSGameTimer.ECSTimerCallback(TeleportPlayerAway), GustPreparationMilliseconds);
        }

        private int TeleportPlayerAway(ECSGameTimer timer)
        {
            GamePlayer target = _gustTarget;
            _gustTarget = null;
            _gustInProgress = false;

            if (target != null && target.IsAlive && Body.InCombat)
            {
                string pronoun = target.Gender == eGender.Female ? "her" : target.Gender == eGender.Male ? "him" : "them";
                BroadcastMessage($"{Body.Name} picked up {target.Name} on gusts of wind and tossed {pronoun} away!");
                target.Out.SendSpellEffectAnimation(target, target, 1735, 0, false, 1);

                // These are Moran's historical camp locations, updated to his current Dartmoor region.
                switch (Util.Random(1, 2))
                {
                    case 1:
                        target.MoveTo(239, 401943, 753091, 222, 3499);
                        break;
                    default:
                        target.MoveTo(239, 401061, 755882, 469, 3050);
                        break;
                }

                PullNearbyCamp(target);
            }

            new ECSGameTimer(Body, new ECSGameTimer.ECSTimerCallback(ResetGust), Util.Random(GustCooldownMinimumMilliseconds, GustCooldownMaximumMilliseconds));
            return 0;
        }

        private void PullNearbyCamp(GamePlayer target)
        {
            int pulled = 0;
            foreach (GameNPC npc in target.GetNPCsInRadius(1200))
            {
                if (npc == Body || !npc.IsAlive)
                    continue;

                npc.StartAttack(target);
                if (++pulled >= NearbyCampPullLimit)
                    break;
            }
        }

        private int ResetGust(ECSGameTimer timer)
        {
            _gustReady = true;
            return 0;
        }

        private void ResetEncounter()
        {
            _gustReady = true;
            _gustInProgress = false;
            _gustTarget = null;
        }

        public override void Notify(DOLEvent e, object sender, EventArgs args)
        {
            base.Notify(e, sender, args);
        }
    }
}
