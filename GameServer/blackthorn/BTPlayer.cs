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

        public BTPlayer(GameClient client, DOLCharacters dbChar) : base(client, dbChar)
        {
        }

        public override void Die(GameObject killer)
        {
            base.Die(killer);

            bool killedByPlayer = killer is GamePlayer || killer is GameSummonedPet;
            if (killedByPlayer || true)
            {
                foreach (InventoryItem item in this.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    if (item.Id_nb.StartsWith("ethereal_orb")) //lazy but screw it 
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
                return true;
            }
            return false;
        }

        public override void GainExperience(eXPSource xpSource, long expTotal, long expCampBonus, long expGroupBonus, long expOutpostBonus, long blackthornBonus, bool sendMessage, bool allowMultiply, bool notify)
        {
            if (Level >= 35)
            {
                Out.SendMessage($"You have reached the maximum level for this test phase!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }

            base.GainExperience(xpSource, expTotal, expCampBonus, expGroupBonus, expOutpostBonus, blackthornBonus, sendMessage, allowMultiply, notify);
        }
        public override void OnRevive(DOLEvent e, object sender, EventArgs args)
        {
            base.OnRevive(e, sender, args);
            IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler("Blackthorn_Bolster");
            if (handler != null)
            {
                handler.Execute(null, this);
            }
            RefreshWorld();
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
            }
            else
            {
                ECSGameEffect bolsterEffect = EffectListService.GetEffectOnTarget(this, eEffect.BGBolster);
                if (bolsterEffect != null)
                    EffectService.RequestImmediateCancelEffect(bolsterEffect);
            }
        }

    }
}
