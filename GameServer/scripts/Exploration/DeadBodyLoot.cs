using System;
using System.Collections.Generic;
using DOL.Database;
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
            ushort[] IDAlb = {1946, 1947, 2066, 2262};
            
            Random ran = new Random();
            int index = ran.Next(IDAlb.Length);
            Model = IDAlb[index];
            RespawnInterval = 10;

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
                    Die(player);
                    interactedWithBody = true;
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
    }

    public class SpawnedUndeadBody : GameNPC
    {
        public override bool AddToWorld()
        {
            Name = "Undead Corpse";
            Model = 446;

            return base.AddToWorld();
        }
    }
}
