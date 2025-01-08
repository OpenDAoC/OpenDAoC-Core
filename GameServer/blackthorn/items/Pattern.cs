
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
            Console.WriteLine($"try combine on {this.Id_nb}");
            // { } brackets indicate a non-null check
            switch (this.Id_nb)
            {
                case { } id when id.Contains("ethereal"):
                    return CombineEtherealItem(player, targetItem);
                case { } id when id.Contains("pattern"):
                    return ApplyPattern(player, targetItem);
                default:
                    return false;
            }
            return true;
        }

        private bool CombineEtherealItem(GamePlayer player, DbInventoryItem targetItem)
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

        public bool ApplyPattern(GamePlayer player, DbInventoryItem targetItem)
        {
            if (this is BlackthornPattern_Speed)
            {
                if(targetItem.Object_Type != this.Object_Type)
                {
                    player.Out.SendMessage("This pattern does not apply to this item.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }
                
                return HandleSpeedPattern(player, targetItem);
            }
            
            return true;
        }

        private bool HandleSpeedPattern(GamePlayer player, DbInventoryItem targetItem)
        {
            var weapon = targetItem as GameInventoryItem;
            if (weapon == null) return false;
            
            if (weapon.Object_Type is < (int)eObjectType._FirstWeapon or > (int)eObjectType._LastWeapon)
            {
                player.Out.SendMessage("You can only apply speed patterns to weapons.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }
            
            //check weapon flags for existing patterns
            bool hasMinusTwoSpeedApplication = (weapon.Flags & (int) eItemFlags.MinusTwoSpeedApplication) == (int)eItemFlags.MinusTwoSpeedApplication;
            bool hasMinusOneSpeedApplication = (weapon.Flags & (int)eItemFlags.MinusOneSpeedApplication) == (int)eItemFlags.MinusOneSpeedApplication;
            bool hasPlusOneSpeedApplication  = (weapon.Flags & (int)eItemFlags.PlusOneSpeedApplication) == (int)eItemFlags.PlusOneSpeedApplication;
            bool hasPlusTwoSpeedApplication  = (weapon.Flags & (int)eItemFlags.PlusTwoSpeedApplication) == (int)eItemFlags.PlusTwoSpeedApplication;
            int amountToChange = 0;
            
            switch (this.SPD_ABS)
            {
                case -2:
                    //check for existence of flag
                    if(hasMinusTwoSpeedApplication)
                    {
                        player.Out.SendMessage("This item already has a -2 pattern applied.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }
                    
                    //calculate sum change from other applications
                    amountToChange = -2;
                    if(hasMinusOneSpeedApplication)
                        amountToChange = -1;
                    if(hasPlusOneSpeedApplication)
                        amountToChange = -3;
                    if(hasPlusTwoSpeedApplication)
                        amountToChange = -4;
                    
                    //apply change
                    targetItem.SPD_ABS += amountToChange;
                    
                    //add new flag
                    weapon.Flags |= (int) eItemFlags.MinusTwoSpeedApplication;
                    //remove other flags
                    weapon.Flags &= (int) ~eItemFlags.MinusOneSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.PlusOneSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.PlusTwoSpeedApplication;
                    
                    break;
                
                case -1:
                    if((weapon.Flags & (int) eItemFlags.MinusOneSpeedApplication) == (int)eItemFlags.MinusOneSpeedApplication)
                    {
                        player.Out.SendMessage("This item already has a -1 pattern applied.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }
          
                    amountToChange = -1;
                    if(hasMinusTwoSpeedApplication)
                        amountToChange = 1;
                    if(hasPlusOneSpeedApplication)
                        amountToChange = -2;
                    if(hasPlusTwoSpeedApplication)
                        amountToChange = -3;
                    
                    targetItem.SPD_ABS += amountToChange;
                    
                    weapon.Flags |= (int) eItemFlags.MinusOneSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.MinusTwoSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.PlusOneSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.PlusTwoSpeedApplication;
                    
                    break;
                case 1:
                    if((weapon.Flags & (int) eItemFlags.PlusOneSpeedApplication) == (int)eItemFlags.PlusOneSpeedApplication)
                    {
                        player.Out.SendMessage("This item already has a +1 pattern applied.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }
                    
                    amountToChange = 1;
                    if(hasMinusTwoSpeedApplication)
                        amountToChange = 3;
                    if(hasMinusOneSpeedApplication)
                        amountToChange = 2;
                    if(hasPlusTwoSpeedApplication)
                        amountToChange = -1;
                    
                    targetItem.SPD_ABS += amountToChange;
                    
                    weapon.Flags |= (int) eItemFlags.PlusOneSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.MinusTwoSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.MinusOneSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.PlusTwoSpeedApplication;
                    
                    break;
                case 2:
                    if((weapon.Flags & (int) eItemFlags.PlusTwoSpeedApplication) == (int)eItemFlags.PlusTwoSpeedApplication)
                    {
                        player.Out.SendMessage("This item already has a +2 pattern applied.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }
                    
                    amountToChange = 2;
                    if(hasMinusTwoSpeedApplication)
                        amountToChange = 4;
                    if(hasMinusOneSpeedApplication)
                        amountToChange = 3;
                    if(hasPlusOneSpeedApplication)
                        amountToChange = 1;
                    
                    targetItem.SPD_ABS += amountToChange;
                    
                    weapon.Flags |= (int) eItemFlags.PlusTwoSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.MinusTwoSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.MinusOneSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.PlusOneSpeedApplication;
                    
                    break;
            }
            
            player.Inventory.RemoveItem(this);
            GameServer.Database.SaveObject(weapon);
            player.Inventory.SaveIntoDatabase(player.InternalID);
            return true;
        }
    }

    public class BlackthornPattern_Speed : BlackthornPattern
    {
    
       
        public BlackthornPattern_Speed() : base()
        {
        }

        public BlackthornPattern_Speed(DbItemTemplate template) : base(template)
        {
        }

        public BlackthornPattern_Speed(DbItemUnique template) : base(template)
        {
        }

        public BlackthornPattern_Speed(DbInventoryItem item) : base(item)
        {
        }
    }
}
