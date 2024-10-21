
using System;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using DOL.Language;
using DOL.GS.PacketHandler;
using DOL.Database;
using DOL.GS.Spells;
using log4net;
using System.Linq;
using DOL.GS.Keeps;

namespace DOL.GS
{
    public class BlackthornPattern : GameInventoryItem
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        public BlackthornPattern()
            : base()
        {
        }
        public BlackthornPattern(DbItemTemplate template)
            : base(template)
        {
        }

        public BlackthornPattern(DbItemUnique template)
            : base(template)
        {
        }

        public BlackthornPattern(DbInventoryItem item)
            : base(item)
        {
            OwnerID = item.OwnerID;
            ObjectId = item.ObjectId;
        }

        public override bool Combine(GamePlayer player, DbInventoryItem targetItem)
        {

            GameNPC nearbyConjurer = null ;
            foreach (GameNPC npc in player.GetNPCsInRadius(500))
            {
                if (npc is EtherealOrbsHandInNPC)
                {
                    nearbyConjurer = npc;
                }
            }
            if (nearbyConjurer== null)
            {
                player.Out.SendMessage($"You need to be near a Orb Conjurer in order to create a new item!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return false;
            }


            bool wrongType = false;

            switch (this.Id_nb)
            {
                case "ethereal_orb_jewelry":
                case "rare_ethereal_orb_jewelry":
                    if (targetItem.Object_Type != (int)eObjectType.Magical)
                    {
                        wrongType = true;
                    }
                    break;
                case "ethereal_orb_armor":
                case "rare_ethereal_orb_armor":
                    if (targetItem.Object_Type < (int)eObjectType._FirstArmor || targetItem.Object_Type > (int)eObjectType._LastArmor)
                    {
                        wrongType = true;
                    }
                    break;
                case "ethereal_orb_weaponry":
                case "rare_ethereal_orb_weaponry":

                    if (targetItem.Object_Type < (int)eObjectType._FirstWeapon || targetItem.Object_Type > (int)eObjectType._LastWeapon)
                    {
                        wrongType = true;
                    }
                    break;
                default:
                    player.Out.SendMessage("I don't know what that item is...", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    return false;
            }



            if (wrongType)
            {
                player.Out.SendMessage($"That is the wrong type of item!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return false;
            }


            GeneratedUniqueItem rogItem = null;
            rogItem = new GeneratedUniqueItem(player.Realm, (eCharacterClass)player.CharacterClass.ID, player.Level, (eObjectType)targetItem.Object_Type, (eInventorySlot)targetItem.Item_Type, targetItem.Type_Damage);
            rogItem.AllowAdd = true;
            rogItem.IsTradable = true;
            rogItem.Price = 1;
            if (this.Id_nb.StartsWith("rare_"))
            {
                rogItem.Quality = Util.Random(94, 98);
            }
            else
            {
                rogItem.Quality = Util.Random(90, 93);
            }
            GameServer.Database.AddObject(rogItem);
            DbInventoryItem invitem = GameInventoryItem.Create<DbItemUnique>(rogItem);

            player.Inventory.RemoveCountFromStack(this, 1);

            player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invitem);
            nearbyConjurer.SayTo(player, $"Here's {invitem.Name}");
            return true;
        }
    }
}
