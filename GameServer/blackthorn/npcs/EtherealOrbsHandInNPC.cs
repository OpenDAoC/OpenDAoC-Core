using System;
using System.Collections;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.Language;
using static DOL.GS.LootGeneratorUniqueItem;

namespace DOL.GS;

public class EtherealOrbsHandInNPC : GameNPC
{

    public override bool Interact(GamePlayer player)
    {
        SayTo(player, $"Hello {player.Name}, do ya have any of those fancy orbs for me?\n\nIf you have any of those fancy shiny orbs you can drop an orb onto an existing item in order to conjure a new item as long as you are in my presence!");
        if (base.Interact(player))
        {
         
            return true;
        }
        return false;
    } 
    public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
    {
        bool triggerResult = false;
        if (source is BTPlayer pl)
        { 
            var eventArgs = new ReceiveItemEventArgs(source, this, item);
            triggerResult = pl.OnDoAction(EPlayerAction.GiveItemToNPC, eventArgs);

            bool secondResult = pl.OnDoAction(EPlayerAction.GiveItemToNPCAutoDestroy, eventArgs);
            if (!triggerResult && secondResult)
            {
                triggerResult = secondResult;
            } 
        }
        if (source is GamePlayer player)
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
            DbInventoryItem invitem = GameInventoryItem.Create<DbItemUnique>(rogItem);

            player.Inventory.RemoveCountFromStack(item, 1);

            player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invitem);
            SayTo(player, $"Here's {invitem.Name}");
            global::Blackthorn.GS.QuestDirector.QuestDirectorNpcBehaviorService.Progress(player,
                new global::Blackthorn.GS.QuestDirector.QuestDirectorObjectiveSignal("use-command", "orb conjure"));


            return true;
        }
        return false;
    }
}