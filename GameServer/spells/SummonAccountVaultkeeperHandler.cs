using System;
using System.Reflection;
using DOL.AI.Brain;
using DOL.GS.PacketHandler;
using DOL.GS.Scripts;

namespace DOL.GS.Spells
{
    [SpellHandler(eSpellType.SummonAccountVaultkeeper)]
    public class SummonAccountVaultkeeperSpellHandler : SpellHandler
    {
        protected AccountVaultKeeper Npc;
        protected ECSGameTimer timer;

        public SummonAccountVaultkeeperSpellHandler(GameLiving caster, Spell spell, SpellLine line)
            : base(caster, spell, line)
        {
        }

        public override void ApplyEffectOnTarget(GameLiving target)
        {
            var template = NpcTemplateMgr.GetTemplate((int) m_spell.Value);

            if (template.ClassType == string.Empty)
                Npc = new AccountVaultKeeper();
            else
            {
                try
                {
                    Npc = new AccountVaultKeeper();
                    Npc = (AccountVaultKeeper) Assembly.GetAssembly(typeof (GameServer)).CreateInstance(template.ClassType, false);
                }
                catch (Exception e)
                {
                }
                if (Npc == null)
                {
                    try
                    {
                        Npc = (AccountVaultKeeper) Assembly.GetExecutingAssembly().CreateInstance(template.ClassType, false);
                    }
                    catch (Exception e)
                    {
                    }
                }
                if (Npc == null)
                {
                    MessageToCaster("There was an error creating an instance of " + template.ClassType + "!",
                        eChatType.CT_System);
                    return;
                }
                Npc.LoadTemplate(template);
            }
           
            Point2D point = m_caster.GetPointFromHeading(m_caster.Heading, 64);
            Npc.X = point.X;
            Npc.Y = point.Y;
            Npc.Z = m_caster.Z;
            Npc.Flags += (byte) GameNPC.eFlags.GHOST + (byte) GameNPC.eFlags.PEACE;
            Npc.CurrentRegion = m_caster.CurrentRegion;
            Npc.Heading = (ushort) ((m_caster.Heading + 2048)%4096);
            Npc.Realm = m_caster.Realm;
            Npc.Level = m_caster.Level;
            Npc.Name = m_caster.Name + "'s Account Vaultkeeper";
            Npc.GuildName = "Temp Worker";
            switch (Npc.Realm)
            {
                case eRealm.Albion:
                    Npc.Model = 10;
                    break;
                case eRealm.Hibernia: 
                    Npc.Model = 307;
                    break;
                case eRealm.Midgard:
                    Npc.Model = 158;
                    break;
                case eRealm.None: 
                    Npc.Model = 10;
                    break;
            }
            Npc.SetOwnBrain(new BlankBrain());
            Npc.AddToWorld();
            timer = new ECSGameTimer(Npc, new ECSGameTimer.ECSTimerCallback(OnEffectExpires), Spell.Duration);
        }

        public int OnEffectExpires(ECSGameTimer timer)
        {
            Npc?.Delete();
            timer.Stop();
            return 0;
        }

        public override bool HasConflictingEffectWith(ISpellHandler compare)
        {
            return false;
        }
    }
}
