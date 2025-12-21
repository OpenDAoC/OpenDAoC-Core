using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;
using log4net;
using System;
using System.Collections.Generic;
using System.Numerics;
using static DOL.GS.EchoService;

namespace Blackthorn.GS { 
    public class EchoCampNPC : GameNPC
    {
        public ushort AliveModel
        {
            get;
            set;
        }
    
        public EchoCamp Camp
        {
            get;
            set;
        }
        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            if (Model != AliveModel)
            {
                int toKill = 0;
                int size = EchoCamp.Members.Count;
                EchoCampNPC campNpc = EchoCamp.NPC;
                foreach (GameNPC onpc in EchoCamp.Members)
                {
                    if (onpc.IsAlive)
                    {
                        toKill += 1;
                    }
                }
                if (toKill == 0)
                {
                    NotifyItsOver();
                }
                else
                {
                    player.Out.SendMessage($"The haunting power of the camp continues to have a hold over me: {(size - toKill)}/{size}", eChatType.CT_ScreenCenter_And_CT_System, eChatLoc.CL_SystemWindow);
                }

                if (toKill < 3)
                {
                    foreach (GameNPC onpc in EchoCamp.Members)
                    {
                        if (onpc.IsAlive)
                        {
                            onpc.WalkTo(this, onpc.MaxSpeedBase);
                        }
                    }
                }
            }
            
            if (!IsCasting && Model == AliveModel && Camp != null)
            {
                this.TargetObject = player;

                // Cast appropriate buff based on camp type
                switch (Camp.Type)
                {
                    case EchoCampType.PowerOverMana:
                        this.Say($"Let my essence restore your vigor.");
                        this.CastSpell(PowerOverManaBuff(player), SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
                        break;
                    case EchoCampType.DamageAdd:
                        this.Say($"Let my gratitude guide your blade.");
                        this.CastSpell(DamageAddBuff(player), SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
                        break;
                    case EchoCampType.HealOverTime:
                        this.Say($"Let my blessing mend your wounds.");
                        this.CastSpell(HealOverTimeBuff(player), SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
                        break;
                   /* case EchoCampType.DirectDamageProc:
                        this.Say($"Let my fury strike through you.");
                        this.CastSpell(DirectDamageProcBuff, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
                        break;
                    case EchoCampType.LifedrainProc:
                        this.Say($"Let my hunger empower you.");
                        this.CastSpell(LifedrainProcBuff, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
                        break;*/
                }
            }
        
            return true;
        }
        private Dictionary<byte, Spell> m_PowerOverManaBuffs = new Dictionary<byte, Spell>();
        private Spell PowerOverManaBuff(GamePlayer player)
        {
            if (m_PowerOverManaBuffs.ContainsKey(player.LevelToUse))
            {
                return m_PowerOverManaBuffs[player.LevelToUse];
            }
            DbSpell spell = new DbSpell();
            spell.AllowAdd = false;
            spell.CastTime = 3;
            spell.RecastDelay = 0;
            spell.Duration = 60 * 30; // 30mins
            spell.Value = Math.Max(1, (player.LevelToUse / 10));
            spell.ClientEffect = 980;
            spell.Icon = 980;
            spell.Name = "Echo's Vigor";
            spell.Message1 = "Your mana flows into power!";
            spell.Message2 = "{0} is blessed with vigor!";
            spell.Message3 = "Your vigor fades.";
            spell.Message4 = "{0}'s vigor fades.";
            spell.Range = 1500;
            spell.SpellID = 99002;
            spell.Target = eSpellTarget.REALM.ToString();
            spell.Type = eSpellType.PowerOverTime.ToString();
            spell.Uninterruptible = true;
            spell.MoveCast = true;
            var pom = new Spell(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Mob_Spells, pom);
            m_PowerOverManaBuffs[player.LevelToUse] = pom;
            return pom;


        }

        private Dictionary<byte, Spell> m_damageAddBuffs = new Dictionary<byte, Spell>();
        private Spell DamageAddBuff(GamePlayer player)
        {
            if (m_damageAddBuffs.ContainsKey(player.LevelToUse))
            {
                return m_damageAddBuffs[player.LevelToUse];
            }   
            DbSpell spell = new DbSpell();
            spell.AllowAdd = false;
            spell.CastTime = 3;
            spell.RecastDelay = 0;
            spell.Duration = 60 * 30; // 30mins
            spell.Damage = Math.Max(2, player.LevelToUse / 5); 
            spell.ClientEffect = 18;
            spell.Icon = 18;
            spell.TooltipId = 18;
            spell.Name = "Echo's Fury";
            spell.Message1 = "Your weapon is blessed by the echoes!";
            spell.Message2 = "{0}'s weapon glows with ethereal power!";
            spell.Message3 = "Your weapon returns to normal.";
            spell.Message4 = "{0}'s weapon returns to normal.";
            spell.Range = 1500;
            spell.SpellID = 99001;
            spell.Target = eSpellTarget.REALM.ToString();
            spell.Type = eSpellType.DamageAdd.ToString();
            spell.DamageType = (int)eDamageType.Energy;
            spell.Uninterruptible = true;
            spell.MoveCast = true;
            var dab = new Spell(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Mob_Spells, dab);
            m_damageAddBuffs[player.LevelToUse] = dab;
            return dab;
        }
         
        private Dictionary<byte, Spell> m_HealOverTimeBuffs = new Dictionary<byte, Spell>();
        private Spell HealOverTimeBuff(GamePlayer player)
        {
            if (m_HealOverTimeBuffs.ContainsKey(player.LevelToUse))
            {
                return m_HealOverTimeBuffs[player.LevelToUse];
            }
            DbSpell spell = new DbSpell();
            spell.AllowAdd = false;
            spell.CastTime = 3;
            spell.RecastDelay = 0;
            spell.Duration = 60 * 30; // 30mins
          //  spell.Value = player.LevelToUse;
            spell.Value = Math.Max(2, player.LevelToUse / 3);
            spell.Frequency = 20; // Every 2 seconds
            spell.ClientEffect = 4413;
            spell.Icon = 4413;
            spell.Name = "Echo's Regeneration";
            spell.Message1 = "You feel the echo's healing energy!";
            spell.Message2 = "{0} is blessed with regeneration!";
            spell.Message3 = "The regeneration fades.";
            spell.Message4 = "{0}'s regeneration fades.";
            spell.Range = 1500;
            spell.SpellID = 99003;
            spell.Target = eSpellTarget.REALM.ToString();
            spell.Type = eSpellType.HealOverTime.ToString();
            spell.Uninterruptible = true;
            spell.MoveCast = true;
            var hot = new Spell(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Mob_Spells, hot);
            m_HealOverTimeBuffs[player.LevelToUse] = hot;
            return hot;
        }

        // Direct Damage Proc Buff
        private Spell m_DirectDamageProcBuff;
        private Spell DirectDamageProcBuff
        {
            get
            {
                if (m_DirectDamageProcBuff == null)
                {
                    DbSpell spell = new DbSpell();
                    spell.AllowAdd = false;
                    spell.CastTime = 3;
                    spell.RecastDelay = 0;
                    spell.Duration = 60 * 30; // 30mins
                    spell.Damage = 25; // Proc damage
                    spell.Frequency = 100; // 10% proc chance
                    spell.ClientEffect = 1254;
                    spell.Icon = 1254;
                    spell.Name = "Echo's Lightning";
                    spell.Message1 = "Lightning crackles around your weapon!";
                    spell.Message2 = "{0}'s weapon crackles with lightning!";
                    spell.Message3 = "The lightning fades.";
                    spell.Message4 = "{0}'s lightning fades.";
                    spell.Range = 1500;
                    spell.SpellID = 99004;
                    spell.Target = eSpellTarget.REALM.ToString();
                    spell.Type = eSpellType.OffensiveProc.ToString();
                    spell.DamageType = (int)eDamageType.Energy;
                    spell.Uninterruptible = true;
                    spell.MoveCast = true;
                    m_DirectDamageProcBuff = new Spell(spell, 50);
                    SkillBase.AddScriptedSpell(GlobalSpellsLines.Mob_Spells, m_DirectDamageProcBuff);
                }
                return m_DirectDamageProcBuff;
            }
        }

        // Lifedrain Proc Buff
        private Spell m_LifedrainProcBuff;
        private Spell LifedrainProcBuff
        {
            get
            {
                if (m_LifedrainProcBuff == null)
                {
                    DbSpell spell = new DbSpell();
                    spell.AllowAdd = false;
                    spell.CastTime = 3;
                    spell.RecastDelay = 0;
                    spell.Duration = 60 * 30; // 30mins
                    spell.Damage = 20; // Lifedrain amount
                    spell.Frequency = 100; // 10% proc chance
                    spell.ClientEffect = 1375;
                    spell.Icon = 1375;
                    spell.Name = "Echo's Vampirism";
                    spell.Message1 = "Dark energy surrounds your weapon!";
                    spell.Message2 = "{0}'s weapon pulses with dark energy!";
                    spell.Message3 = "The dark energy fades.";
                    spell.Message4 = "{0}'s dark energy fades.";
                    spell.Range = 1500;
                    spell.SpellID = 99005;
                    spell.Target = eSpellTarget.REALM.ToString();
                    spell.Type = eSpellType.Lifedrain.ToString();
                    spell.DamageType = (int)eDamageType.Body;
                    spell.Uninterruptible = true;
                    spell.MoveCast = true;
                    m_LifedrainProcBuff = new Spell(spell, 50);
                    SkillBase.AddScriptedSpell(GlobalSpellsLines.Mob_Spells, m_LifedrainProcBuff);
                }
                return m_LifedrainProcBuff;
            }
        }
    
        public void NotifyItsOver()
        {
            //pick a player to walk up to
            GamePlayer pickedPlayer = null;
            foreach (GamePlayer pl in this.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                pl.Out.SendSpellEffectAnimation(this, this, 1315, 0, false, 1);
                pl.Out.SendMessage($"{this.Name} yells, The curse is lifted! my soul is my own again!", DOL.GS.PacketHandler.eChatType.CT_System, DOL.GS.PacketHandler.eChatLoc.CL_ChatWindow);
                if (pickedPlayer == null)
                {
                    pickedPlayer = pl;
                //    this.WalkTo(pl, 300);
                }
            }
            this.Model = AliveModel;

            new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(timer => RemoveNPC(timer)), 180 * 1000);

        }

        public int RemoveNPC(ECSGameTimer timer)
        {
            if (this.ObjectState == eObjectState.Active)
            {
                this.RemoveFromWorld();
                this.Delete();
            }
            return 0;
        }
        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (source is GamePlayer p && p.Client.Account.PrivLevel >= (int)ePrivLevel.GM)
            {
                switch (text)
                {
                    case "view":
                        foreach (GameNPC n in this.GetNPCsInRadius(WorldMgr.VISIBILITY_DISTANCE))
                        {
                            if (n.EchoCamp != null && !(n is EchoCampNPC))
                            {
                                p.MoveTo(n.CurrentRegionID, n.X, n.Y, n.Z, 1);
                            }
                        }
                        break;
                    

                }
                if (text.StartsWith("buff"))
                {
                    this.TargetObject = source as GamePlayer;
                    BTPlayer player = source as BTPlayer;
                    EchoCampType id = (EchoCampType)byte.Parse(text.Replace("buff", ""));
                    switch (id)
                    {
                        case EchoCampType.PowerOverMana:
                            this.Say($"Let my essence restore your vigor.");
                            this.CastSpell(PowerOverManaBuff(player), SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
                            break;
                        case EchoCampType.DamageAdd:
                            this.Say($"Let my gratitude guide your blade.");
                            this.CastSpell(DamageAddBuff(player), SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
                            break;
                        case EchoCampType.HealOverTime:
                            this.Say($"Let my blessing mend your wounds.");
                            this.CastSpell(HealOverTimeBuff(source as GamePlayer), SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
                            break;
                            /*
                        case EchoCampType.DirectDamageProc:
                            this.Say($"Let my fury strike through you.");
                            this.CastSpell(DirectDamageProcBuff, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
                            break;
                        case EchoCampType.LifedrainProc:
                            this.Say($"Let my hunger empower you.");
                            this.CastSpell(LifedrainProcBuff, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
                            break;*/
                    }
                }

            }

            return base.WhisperReceive(source, text);
        }
        public class EchoCampNPCBrain : StandardMobBrain
        {
            public override void Think()
            {
                base.Think();
                /*
                if (this.Body.CurrentSpeed == 0)
                {
                    GamePlayer playerToBuff = null;
                    foreach (GamePlayer pl in this.Body.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    {
                        var existingDA = pl.effectListComponent.GetSpellEffects(eEffect.DamageAdd);
                        if (existingDA.Count == 0)
                        {
                            playerToBuff = pl;
                        }
                    }
                    if (playerToBuff != null)
                    {
                        this.Body.TargetObject = playerToBuff;
                        if (this.Body.GetDistanceTo(playerToBuff) > 300)
                        {
                            this.Body.WalkTo(playerToBuff, 300);
                        } else
                        {
                            EchoCampNPC n = this.Body as EchoCampNPC;
                            n.CastDamageAdd();
                        }
                    }
                }*/
            }
        }
    }
}