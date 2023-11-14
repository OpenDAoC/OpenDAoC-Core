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

namespace DOL.GS
{
    public class BTPlayer : GamePlayer
    {

        public BTPlayer(GameClient client, DOLCharacters dbChar) : base(client, dbChar)
        {
        }


        public override byte GetDisplayLevel(GamePlayer player)
        {
            if (player.Bolstered)
            {
                //Player lvltouse = 35, this level = 33
                //diff is 2
                int diff = (int)player.LevelToUse - (int)this.Level;
                //Console.WriteLine($"{ player.Name} - {Name} Diff is {diff}  lvl: {this.Level}  lvl:{player.LevelToUse}");
                return (byte)(player.Level - diff);
            }
            return base.GetDisplayLevel(player);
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
