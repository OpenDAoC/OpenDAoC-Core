using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.Keeps;
using DOL.Language;
using DOL.GS.Movement;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;

namespace DOL.GS
{
	/// <summary>
	/// Represents an in-game merchant
	/// </summary>
	public class GameGuardOrbConjurer : GameKeepGuard
	{
		public override bool Interact(GamePlayer player)
        {
            if (player.Realm == Realm)
            {
                SayTo(player, $"Hello {player.Name}, do ya have any of those fancy orbs for me?");
                if (base.Interact(player))
                {
                 
                    return true;
                } 
            }
            else
            {
                SayTo(player, $"{player.RaceName}, go away! I dont want your offer!");
            }
            return false;
        }

        protected override bool ReceiveGuardItem(GameLiving source, DbInventoryItem item)
        {
            if (source is GamePlayer player && source.Realm == Realm)
            {
                eObjectType objectType = eObjectType.AlchemyTincture;

                switch (item.Id_nb)
                {
                    case "ethereal_orb_jewelry":
                    case "rare_ethereal_orb_jewelry":
                        objectType = eObjectType.Magical;
                        break;
                    case "ethereal_orb_armor":
                    case "rare_ethereal_orb_armor":
                        objectType = LootGeneratorUniqueItem.GetArmorType(player.Realm, (eCharacterClass)player.CharacterClass.ID, player.Level);
                        break;
                    case "ethereal_orb_weaponry":
                    case "rare_ethereal_orb_weaponry":
                        objectType = GeneratedUniqueItem.GetWeaponType(player.Realm, (eCharacterClass)player.CharacterClass.ID, player);
                        break;
                    default:
                        SayTo(player, "I don't know what that item is...");
                        return false;
                }

                if (objectType == eObjectType.AlchemyTincture)
                {
                    SayTo(player, $"Something went wrong");
                    return false;
                }
                //This shiny magical orb can be exchanged for an item of high quality at your Portal Keep
                GeneratedUniqueItem rogItem = null;
                rogItem = new GeneratedUniqueItem(player.Realm, (eCharacterClass)player.CharacterClass.ID, player.Level, objectType);
                rogItem.AllowAdd = true;
                rogItem.IsTradable = true;
                rogItem.Price = 1;
                if (item.Id_nb.StartsWith("rare_"))
                {
                    rogItem.Quality = Util.Random(94, 98);
                } 
                else
                {
                    rogItem.Quality = Util.Random(90, 93);
                }
                GameServer.Database.AddObject(rogItem);
                DbInventoryItem inv = GameInventoryItem.Create<DbItemUnique>(rogItem);

                player.Inventory.RemoveCountFromStack(item, 1);

                player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, inv);
                SayTo(player, $"Here's {inv.Name}");
                global::Blackthorn.GS.QuestDirector.QuestDirectorNpcBehaviorService.Progress(player,
                    new global::Blackthorn.GS.QuestDirector.QuestDirectorObjectiveSignal("use-command", "orb conjure"));


                return true;
            }
            return false;
        }
	}
}