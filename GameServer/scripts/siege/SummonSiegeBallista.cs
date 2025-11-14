using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
    [SpellHandler(eSpellType.SummonSiegeBallista)]
    public class SummonSiegeBallista : SpellHandler
    {
	    public SummonSiegeBallista(GameLiving caster, Spell spell, SpellLine line)
            : base(caster, spell, line) { }


        public override bool StartSpell(GameLiving target)
        {
            if (!Caster.CurrentZone.IsOF || Caster.CurrentRegion.IsDungeon)
            {
			    MessageToCaster("You cannot use siege weapons here!", PacketHandler.eChatType.CT_SpellResisted);
			    return false;
		    }
            
            foreach (AbstractArea area in Caster.CurrentAreas)
            {
	            if (area is KeepArea)
	            {
		            if (((KeepArea)area).Keep.IsPortalKeep)
		            {
			            MessageToCaster("You cannot use siege weapons here (PK)!", PacketHandler.eChatType.CT_SpellResisted);
			            return false;
		            }
	            }
            }

            return base.StartSpell(target);
        }    
	    public override void ApplyEffectOnTarget(GameLiving target)
        {
	        
	        if (!Caster.CurrentZone.IsOF || Caster.CurrentRegion.IsDungeon){
		        MessageToCaster("You cannot use siege weapons here!", PacketHandler.eChatType.CT_SpellResisted);
		        return;
	        }
	        
            base.ApplyEffectOnTarget(target);

            if (Caster is not GamePlayer player)
                return;

            var template = new DbItemTemplate
            {
                Id_nb = "siege_ballista_blueprint",
                Name = "Ballista Blueprint",
                Level = 1,
                Object_Type = (int)eObjectType.SiegeBalista,
                Item_Type = (int)eInventorySlot.FirstBackpack,
                Model = 485,
                IsDropable = true,
                IsPickable = true,
                MaxCount = 1,
                PackSize = 1,
                Quality = 100
            };

            var blueprintItem = new GameSiegeBlueprint(template)
            {
                SiegeLevel = 3
            };

            if (!player.Inventory.AddTemplate(blueprintItem, 1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                player.Out.SendMessage("Your inventory is full!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            player.Out.SendMessage("You received a Ballista Blueprint. Use it to place a build site.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public override bool CheckBeginCast(GameLiving selectedTarget)
        {
	        if (!Caster.CurrentZone.IsOF || Caster.CurrentRegion.IsDungeon){
		        MessageToCaster("You cannot use siege weapons here!", PacketHandler.eChatType.CT_SpellResisted);
		        return false;
	        }

            return base.CheckBeginCast(selectedTarget);
        }

        public override IList<string> DelveInfo
		{
			get
			{
				var list = new List<string>();
				list.Add(string.Format("  {0}", ShortDescription));

				return list;
			}
		}
    }
}
