using System.Collections.Generic;
using System.Reflection;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Effects;
using DOL.Database;

using DOL.AI.Brain;
using log4net;
using DOL.GS.Scripts;


namespace DOL.GS.RealmAbilities
{
    public class AtlasOF_SeveringTheTether : TimedRealmAbility
    {
        const int DURATION = 60000;
        const int REUSE_DELAY = 900;
        const int EFFECT_RADIUS = 1000;
        const int RANGE = 1500;

        private GamePlayer m_player;
        public AtlasOF_SeveringTheTether(DbAbility dba, int level) : base(dba, level) { }

        public override int CostForUpgrade(int level)
        {
            return 10;
        }

        public override void Execute(GameLiving living)
        {
            if (living == null) return;
            if (CheckPreconditions(living, DEAD | SITTING | MEZZED | STUNNED)) return;

            GameObject anchor = null;

            if (living.TargetObject is GameLiving targetLiving && targetLiving.IsAlive && living.TargetInView)
            {
                if (living is GamePlayer caster)
                {
                    // Check if target is attackable
                    if (!GameServer.ServerRules.IsAllowedToAttack(caster, targetLiving, true))
                    {
                        caster.Out.SendMessage("You can only use this ability on enemy targets!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }
                }
                anchor = targetLiving;
            }

            if (anchor == null && (living.GroundTarget == null || !living.GroundTargetInView))
            {
                if (living is GamePlayer p)
                    p.Out.SendMessage($"You must have a valid target or ground target in sight!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            Point3D anchorPoint = (anchor != null) ? new Point3D(anchor.X, anchor.Y, anchor.Z) : living.GroundTarget;

            if (!living.IsWithinRadius(anchorPoint, RANGE))
            {
                if (living is GamePlayer p)
                    p.Out.SendMessage($"You must be within {RANGE} of your target!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (living is GamePlayer player)
                m_player = player;

            foreach (GameLiving enemyPet in SelectTargets(anchorPoint))
            {
                m_player.Out.SendMessage($"You Cast Severing The Tether! on {enemyPet.Name}", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                ECSGameEffectFactory.Create(new(enemyPet, DURATION, 1), m_player, static (in i, caster) => new AtlasOF_SeveringTheTetherECSEffect(i, caster));
            }
            DisableSkill(living);
        }

        protected List<GameNPC> SelectTargets(Point3D anchor)
        {
            List<GameNPC> potentialTargets = new();

            foreach (GameNPC npc in WorldMgr.GetNPCsCloseToSpot(m_player.CurrentRegionID, anchor.X, anchor.Y, anchor.Z, EFFECT_RADIUS))
            {
                if (!GameServer.ServerRules.IsAllowedToAttack(m_player, npc, true))
                    continue;

                if (npc.IsAlive && npc.Brain != null)
                {
                    if (npc.Brain is IControlledBrain)
                    {
                        if (npc.Brain is BdPetBrain)
                        {
                            npc.Die(m_player);
                        }
                        else if (npc.Brain is NecromancerPetBrain)
                        {
                            // Necromancer pets are immune to Severing the Tether
                            continue;
                        }
                        else
                        {
                            potentialTargets.Add(npc);
                        }
                    }
                }
            }
            return potentialTargets;
        }

        public override int GetReUseDelay(int level)
        {
            return REUSE_DELAY;

        }
        public override int MaxLevel { get { return 1; } }

        public override void AddEffectsInfo(IList<string> list)
        {
            list.Add("Target: Ground Target AOE");
            list.Add($"Radius: {EFFECT_RADIUS}");
            list.Add($"Duration: {DURATION/1000} seconds");
            list.Add("Casting time: instant");
        }

        public override void AddReUseDelayInfo(IList<string> list)
        {
            list.Add($"Re-Use Time: {REUSE_DELAY/60} minutes");
        }

    }
}
