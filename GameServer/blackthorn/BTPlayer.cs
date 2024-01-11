using System;
using System.Collections.Generic;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.Language;
using System.Reflection;
using JNogueira.Discord.Webhook.Client;
using log4net;
using DOL.GS.Keeps;
using DOL.Database;
using ECS.Debug;
using DOL.GS.API;
using System.Linq;

namespace DOL.GS
{
    public class BTPlayer : GamePlayer
    {

        public BTPlayer(GameClient client, DbCoreCharacter dbChar) : base(client, dbChar)
        {
        }

        public override void Die(GameObject killer)
        {
            base.Die(killer);

            bool killedByPlayer = killer is GamePlayer || killer is GameSummonedPet;
            if (killedByPlayer || true)
            {
                foreach (DbInventoryItem item in this.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    if (item.Id_nb.Contains("ethereal_orb_")) //lazy but screw it 
                    {
                        this.Out.SendMessage($"Your {item.Name} has fallen out of your inventory!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);

                        this.Inventory.RemoveItem(item);


                        WorldInventoryItem loot = new WorldInventoryItem(item);
                        loot.X = X;
                        loot.Y = Y;
                        loot.Z = Z;
                        loot.Heading = Heading;
                        loot.CurrentRegion = CurrentRegion;
                        loot.Name = $"ethereal orbs";
                        (loot as WorldInventoryItem).Item.IsCrafted = false;
                        (loot as WorldInventoryItem).Item.Creator = Name;
                        if (((WorldInventoryItem)loot).Item.PackSize > 1 && ((WorldInventoryItem)loot).Item.MaxCount >= ((WorldInventoryItem)loot).Item.PackSize)
                        {
                            ((WorldInventoryItem)loot).Item.Count = ((WorldInventoryItem)loot).Item.PackSize;
                        }
                        loot.AddToWorld();

                    }
                }
            }
        }

        
        public override void OnSkillTrained(Specialization skill)
        {
            base.OnSkillTrained(skill);

            if (Bolstered)
            {
                ECSGameEffect bolsterEffect = EffectListService.GetEffectOnTarget(this, eEffect.BGBolster);
                if (bolsterEffect != null)
                    EffectService.RequestImmediateCancelEffect(bolsterEffect);

                IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler("Blackthorn_Bolster");
                if (handler != null)
                {
                    handler.Execute(null, this);
                }
                RefreshWorld();
            }
        }


        public override byte GetDisplayLevel(GamePlayer viewer)
        {
            if (viewer.Bolstered)
            {
                //Player lvltouse = 35, this level = 33
                //diff is 2
                /*
                int diff = (int)viewer.LevelToUse - (int)this.Level;
                int ret = (int)viewer.Level - diff;
                Console.WriteLine($"GamePlayer GetDisplayLevel {viewer.Name} - {Name} Diff is {diff}  lvl: {this.Level}  lvl:{viewer.LevelToUse} ret:{ret}");
                */

                if (viewer.Name == this.Name) base.GetDisplayLevel(viewer);
                return Math.Min((byte)50, viewer.Level);

                /*
                return base.GetDisplayLevel(viewer);
                return (byte)ret;*/
            }
            return base.GetDisplayLevel(viewer);
        }

        private ECSGameTimer m_LootObjectTimer;

        /// <summary>
        /// Get and set the LootObjectTimer
        /// </summary>
        public ECSGameTimer LootObjectTimer
        {
            get { return m_LootObjectTimer; }
            set { m_LootObjectTimer = value; }
        }
        public override ushort CurrentRegionID 
        { 
            get
            {
                return base.CurrentRegionID;
            }
            set 
            {
                if (value != base.CurrentRegionID)
                {
                    OnChangeRegion(value);
                }
                base.CurrentRegionID = value;
            }
        }

        public override int Health 
        { 
            get
            {
                if (IsSimulatedPlayer)
                {
                    return MaxHealth;
                }
                
                return base.Health;

            }
            set => base.Health = value; }

        public override int Mana 
        { 
            get
            {
                if (IsSimulatedPlayer)
                {
                    return 1000000;
                }
                return base.Mana;
            }
            set => base.Mana = value; 
        }
        public override Region CurrentRegion { 
            set {
                
                if (value != null && value.ID != base.CurrentRegionID)
                {
                    OnChangeRegion(value.ID );
                }
                base.CurrentRegion = value;
            }
        }

        public DBPlayerSettings Settings
        {
            get
            {
                return GameServer.Database.FindObjectByKey<DBPlayerSettings>(this.DBCharacter.ObjectId);
            }
        }


        //yesss lets write some lazy code
        bool receivedEntryMessage = false;
        public override bool AddToWorld()
        {
            if (base.AddToWorld())
            {

                DBPlayerSettings settings = this.Settings;
                if (settings == null)
                {
                    GameServer.Database.AddObject(new DBPlayerSettings()
                    {
                        WorldCMMoney = 0,
                        PlayerID = this.DBCharacter.ObjectId,
                        Dirty = true
                    });
                }

                if (!receivedEntryMessage)
                {
                    receivedEntryMessage = true;
                    Out.SendMessage($"Welcome to Blackthorn's Alpha Play Test!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                  /*  Out.SendMessage($"For this play test the whole Level 1 - 35 experience is available, however you will not gain experience past level 35.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"We are mostly looking for feedback on our Battleground system", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"You can talk to your class trainer to get Instant Level 10 and free gear to get you started, you will then be able to go directly to the Battleground!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"We are using a modified Old Thidranki which is level 10 - 35, once you enter the zone you will receive a Bolster Buff", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"The Bolster Buff enhances your character - as a level 10 you will be almost as strong as a level 35, and everyone cons yellow to each other.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);*/
                    Out.SendMessage($"If you have any feedback or bug reports please post them in our Discord", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                }
                return true;
            }
            return false;
        }

        public override void GainExperience(eXPSource xpSource, long expTotal, long expCampBonus, long expGroupBonus, long expOutpostBonus, long blackthornBonus, bool sendMessage, bool allowMultiply, bool notify)
        {

            base.GainExperience(xpSource, expTotal, expCampBonus, expGroupBonus, expOutpostBonus, blackthornBonus, sendMessage, allowMultiply, notify);
        }
        public override void OnRevive(DOLEvent e, object sender, EventArgs args)
        {
            base.OnRevive(e, sender, args);
            if (Bolstered)
            {
                IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler("Blackthorn_Bolster");
                if (handler != null)
                {
                    handler.Execute(null, this);
                }
                RefreshWorld();
            }
        }
        public override void OnLevelUp(int previouslevel)
        {
            base.OnLevelUp(previouslevel);

            if (Bolstered)
            {
                ECSGameEffect bolsterEffect = EffectListService.GetEffectOnTarget(this, eEffect.BGBolster);
                if (bolsterEffect != null)
                    EffectService.RequestImmediateCancelEffect(bolsterEffect);

                IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler("Blackthorn_Bolster");
                if (handler != null)
                {
                    handler.Execute(null, this);
                }
                RefreshWorld();
            }
        }
        public override void Release(eReleaseType releaseCommand, bool forced)
        {
            base.Release(releaseCommand, forced);
            if (Bolstered)
            {
                IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler("Blackthorn_Bolster");
                if (handler != null)
                {
                    handler.Execute(null, this);
                }
            }
        }

        public List<DBMacro> Macros = new List<DBMacro>();
        public List<Spell> SpellMacros = new List<Spell>();
        public MacroSpecialization MacroSpecialization = null;
        public override void LoadFromDatabase(DataObject obj)
        {
            base.LoadFromDatabase(obj);

            Macros = GameServer.Database.SelectObjects<DBMacro>(DB.Column("PlayerID").IsEqualTo(ObjectId)).ToList();
            LoadMacroData();


        }
        public void LoadMacroData()
        {
            SpellMacros = new List<Spell>();
            foreach (var macro in Macros)
            {
                MacroSpell spell = new MacroSpell(macro.Name, 100000 + SpellMacros.Count, (ushort)macro.Icon, 1, 0, eSpellType.Macro);
                spell.Macro = macro;
                SpellMacros.Add(spell);

            }
            if (Macros.Count > 0)
            {
                MacroSpecialization = new MacroSpecialization("Macros", "Macros", 1);
            }

            Console.WriteLine($"Player loaded, has {Macros.Count} macros {SpellMacros.Count} SpellMacros");
        }
        public override IList<Specialization> GetSpecList()
        {
            var basebase = base.GetSpecList();
            if (MacroSpecialization != null)
            {
                Console.WriteLine($"             Added macro spec");
                basebase.Add(MacroSpecialization);
            }
            return basebase;

        }
        public virtual void OnChangeRegion(ushort newRegionId)
        {
            if (newRegionId == 238)
            {/*
                IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler("Blackthorn_Bolster");
                if (handler != null)
                {
                    handler.Execute(null, this);
                }
                RefreshWorld();*/


               
                foreach (ECSGameEffect effect in this.effectListComponent.GetAllEffects())
                {
                    if (effect is Blackthorn_BGBolsterECSEffect) continue;
                    EffectService.RequestCancelEffect(effect);
                }
            }
            else
            {
                //note this will strip buffs for every zone change
                foreach (ECSGameEffect effect in this.effectListComponent.GetAllEffects())
                {
                    if (effect is Blackthorn_BGBolsterECSEffect) continue;
                    EffectService.RequestCancelEffect(effect);
                }

                ECSGameEffect bolsterEffect = EffectListService.GetEffectOnTarget(this, eEffect.BGBolster);
                if (bolsterEffect != null)
                    EffectService.RequestImmediateCancelEffect(bolsterEffect);
            }
        }

        public override List<Tuple<Skill, Skill>> GetAllUsableSkills(bool update = false)
        {
            var baseSkills = base.GetAllUsableSkills(update);
            return baseSkills;
        }

    }
}
