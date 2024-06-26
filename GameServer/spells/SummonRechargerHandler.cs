using System;
using System.Reflection;
using System.Runtime.InteropServices.JavaScript;
using DOL.AI.Brain;
using DOL.GS.PacketHandler;
using DOL.GS.Scripts;

namespace DOL.GS.Spells
{
    [SpellHandler("SummonRecharger")]
    public class SummonRechargerSpellHandler : SpellHandler
    {
        protected SummonedRecharger RechargerNPC;
        protected ECSGameTimer timer;

        public SummonRechargerSpellHandler(GameLiving caster, Spell spell, SpellLine line)
            : base(caster, spell, line)
        {
        }

        public override void ApplyEffectOnTarget(GameLiving target)
        {
            var template = NpcTemplateMgr.GetTemplate((int) m_spell.Value);
            
            if (template.ClassType == "")
                RechargerNPC = new SummonedRecharger();
            else
            {
                try
                {
                    RechargerNPC = new SummonedRecharger();
                    RechargerNPC = (SummonedRecharger) Assembly.GetAssembly(typeof (GameServer)).CreateInstance(template.ClassType, false);
                }
                catch (Exception e)
                {
                    
                }
                if (RechargerNPC == null)
                {
                    try
                    {
                        RechargerNPC = (SummonedRecharger) Assembly.GetExecutingAssembly().CreateInstance(template.ClassType, false);
                    }
                    catch (Exception e)
                    {
                        
                    }
                }
                if (RechargerNPC == null)
                {
                    MessageToCaster("There was an error creating an instance of " + template.ClassType + "!",
                        eChatType.CT_System);
                    return;
                }
                RechargerNPC.LoadTemplate(template);
            }
           
            Point2D point = m_caster.GetPointFromHeading(m_caster.Heading, 64);
            RechargerNPC.X = point.X;
            RechargerNPC.Y = point.Y;
            RechargerNPC.Z = m_caster.Z;
            RechargerNPC.Flags += (byte) GameNPC.eFlags.PEACE;
            RechargerNPC.CurrentRegion = m_caster.CurrentRegion;
            RechargerNPC.Heading = (ushort) ((m_caster.Heading + 2048)%4096);
            RechargerNPC.Realm = m_caster.Realm;
            RechargerNPC.Level = m_caster.Level;
            RechargerNPC.Size = 45;
            RechargerNPC.Name = m_caster.Name + "'s Recharger";
            RechargerNPC.GuildName = m_caster.Name + "'s Helper";
            
            GameNpcInventoryTemplate temp = new GameNpcInventoryTemplate();
            switch (RechargerNPC.Realm)
            {
                case eRealm.Albion:
                    RechargerNPC.Model = m_caster.Model;
                    temp.AddNPCEquipment(eInventorySlot.TorsoArmor, 58, 43);
                    temp.AddNPCEquipment(eInventorySlot.FeetArmor, 143, 43);
                    temp.AddNPCEquipment(eInventorySlot.Cloak, 57);
                    break;
                case eRealm.Hibernia:
                    RechargerNPC.Model = m_caster.Model;
                    temp.AddNPCEquipment(eInventorySlot.TorsoArmor, 58, 27);
                    break;
                case eRealm.Midgard:
                    RechargerNPC.Model = m_caster.Model;
                    temp.AddNPCEquipment(eInventorySlot.TorsoArmor, 245);
                    temp.AddNPCEquipment(eInventorySlot.ArmsArmor, 247);
                    temp.AddNPCEquipment(eInventorySlot.LegsArmor, 246);
                    temp.AddNPCEquipment(eInventorySlot.HandsArmor, 248);
                    temp.AddNPCEquipment(eInventorySlot.FeetArmor, 249);
                    temp.AddNPCEquipment(eInventorySlot.LeftHandWeapon, 565);
                    break;
                case eRealm.None:
                    RechargerNPC.Model = 10;
                    break;
            }
            RechargerNPC.Inventory = temp.CloseTemplate();
            RechargerNPC.SetOwnBrain(new BlankBrain());
            RechargerNPC.AddToWorld();

            timer = new ECSGameTimer(RechargerNPC, new ECSGameTimer.ECSTimerCallback(OnEffectExpires), Spell.Duration);
            timer.Start();
        }

        public int OnEffectExpires(ECSGameTimer timer)
        {
            RechargerNPC?.Delete();
            return 0;
        }

        public override bool IsOverwritable(ECSGameSpellEffect compare)
        {
            return false;
        }
    }
}
