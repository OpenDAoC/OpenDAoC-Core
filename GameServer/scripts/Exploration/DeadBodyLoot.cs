using System;
using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DOL.GS.Scripts
{
    public class DeadBodyLoot : GameTrainingDummy
    {
        private bool interactedWithBody = false;

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
            {
                return false;
            }

            if (!interactedWithBody)
            {
                InteractWithGameLivingObject(player);
            }

            return true;
        }


        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (!base.WhisperReceive(source, text)) return false;
            if (!(source is GamePlayer player)) return false;

            return true;
        }

        public override bool AddToWorld()
        {
            Name = "Remains of Pilzpower";
            GuildName = "Dead Body";
            CurrentSpeed = 0;
            ushort[] IDAlb = { 1946, 1947, 2066, 2262 };

            Random ran = new Random();
            int index = ran.Next(IDAlb.Length);
            Model = IDAlb[index];
            RespawnInterval = 6000; // 1 minute

            //add random equipment, if skeleton has torso equiped, you get this as loot
            //placeholder
            //Inventory = new GameNPCInventory(GameNpcInventoryTemplate.EmptyTemplate);

            GameNpcInventoryTemplate templateHib = new GameNpcInventoryTemplate();
            templateHib.AddNPCEquipment(eInventorySlot.TorsoArmor, 66, 7);
            templateHib.AddNPCEquipment(eInventorySlot.HandsArmor, 381);
            templateHib.AddNPCEquipment(eInventorySlot.FeetArmor, 402);
            templateHib.AddNPCEquipment(eInventorySlot.TwoHandWeapon, 468);
            Inventory = templateHib.CloseTemplate();

            return base.AddToWorld();
        }

        public void SendReply(GamePlayer player, string msg)
        {
            player.Out.SendMessage(msg, eChatType.CT_Merchant, eChatLoc.CL_PopupWindow);
        }

        public void InteractWithGameLivingObject(GameLiving player)
        {
            int possibleInteraction = Util.Random(0, 4);
            
            switch (possibleInteraction)
            {
                case 0:
                    interactedWithBody = true;
                    new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(timer => SpawnRitual(timer, player)), 500);
                    new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(DeadBodyDies), Util.Random(3500, 4000));
                    break;
                case 1:
                    this.Emote(eEmote.Wave);
                    interactedWithBody = true;
                    break;
                case 2:
                    Die(player);
                    interactedWithBody = true;
                    break;
                case 3:
                    Die(player);
                    interactedWithBody = true;
                    break;
                case 4:
                    Die(player);
                    interactedWithBody = true;
                    break;
                default:
                    interactedWithBody = true;
                    break;
            }
        }

        public int DeadBodyDies(ECSGameTimer timer)
        {
            Die(this);
            return 0;
        }
        public int EffectDies(ECSGameTimer timer, GameNPC effect)
        {
            effect.Die(this);
            return 0;
        }

        public int SpawnRitual(ECSGameTimer gameTimer, GameLiving player)
        {
            GameNPC effect = new GameNPC();
            effect.Name = "dark crystal effect";
            effect.Model = 1822;
            effect.Size = 100;
            effect.Level = 1;
            effect.Flags = eFlags.CANTTARGET | eFlags.DONTSHOWNAME;
            effect.RespawnInterval = -1;
            effect.CurrentRegion = this.CurrentRegion;
            effect.CurrentRegionID = this.CurrentRegionID;
            effect.X = X;
            effect.Y = Y;
            effect.Z = Z;
            effect.Heading = Heading;
            StandardMobBrain brain = new StandardMobBrain();
            effect.SetOwnBrain(brain);
            effect.AddToWorld();
            new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(timer => EffectDies(timer, effect)), 2000);
            new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(timer => SpawnUndeadCorpse(timer, player)), 2000);
            return 0;
        }
        public int SpawnUndeadCorpse(ECSGameTimer timer, GameLiving player)
        {
            GameNPC corpse = new GameNPC();
            corpse.Name = "Undead Corpse";
            corpse.Model = 446;
            corpse.Level = (byte)(player.Level - 1);
            corpse.RespawnInterval = -1;
            corpse.CurrentRegion = this.CurrentRegion;
            corpse.CurrentRegionID = this.CurrentRegionID;
            corpse.Heading = Heading;
            corpse.X = X;
            corpse.Y = Y;
            corpse.Z = Z;
            corpse.MaxSpeedBase = 180;
            StandardMobBrain brain = new StandardMobBrain();
            corpse.SetOwnBrain(brain);
            brain.AggroRange = 1000;
            brain.AggroLevel = 100;
            
            corpse.AddToWorld();

            if (player.IsAlive)
            {
                corpse.StartAttack(player);
            }
            return 0;
        }
    }
}
