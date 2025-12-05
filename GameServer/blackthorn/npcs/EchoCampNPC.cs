using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.Spells;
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
            if (!IsCasting && Model == AliveModel)
            {
                this.TargetObject = player;
                // Cast damage add buff on the player
                this.Say($"Let my gratitude guide your blade.");
                this.CastSpell(DamageAddBuff, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
            }
        
            return true;
        }
        public void CastDamageAdd()
        {
        
            this.CastSpell(DamageAddBuff, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
        }

        private Spell m_DamageAddBuff;
        private Spell m_DamageAddBuff2;
        private Spell DamageAddBuff
        {
            get
            {
                if (m_DamageAddBuff2 == null)
                {
                    DbSpell spell = new DbSpell();
                    spell.AllowAdd = false;
                    spell.CastTime = 3;
                    spell.RecastDelay = 0;
                    spell.Duration = 60 * 30; // 30mins
                    spell.Damage = 12; // 12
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
                    m_DamageAddBuff2 = new Spell(spell, 50);
                    SkillBase.AddScriptedSpell(GlobalSpellsLines.Mob_Spells, m_DamageAddBuff2);
                }
                return m_DamageAddBuff2;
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
            if (source is GamePlayer p && p.Client.Account.PrivLevel >= (int)ePrivLevel.GM && text == "view")
            {
                foreach (GameNPC n in this.GetNPCsInRadius(WorldMgr.VISIBILITY_DISTANCE))
                {
                    if (n.EchoCamp != null)
                    {
                        p.MoveTo(n.CurrentRegionID, n.X, n.Y, n.Z, 1);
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