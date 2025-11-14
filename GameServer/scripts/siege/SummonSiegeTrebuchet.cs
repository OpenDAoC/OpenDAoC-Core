using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
    [SpellHandler(eSpellType.SummonSiegeTrebuchet)]
    public class SummonSiegeTrebuchet : SpellHandler
    {
	    public SummonSiegeTrebuchet(GameLiving caster, Spell spell, SpellLine line)
            : base(caster, spell, line) { }

        public override bool StartSpell(GameLiving target)
        {
            if (!Caster.CurrentZone.IsOF || Caster.CurrentRegion.IsDungeon)
            {
			    MessageToCaster("You cannot use siege weapons here!", PacketHandler.eChatType.CT_SpellResisted);
			    return false;
		    }

            var currentAreas = Caster.CurrentAreas.ToList();
            
            foreach (var area1 in currentAreas)
            {
	            var area = (AbstractArea) area1;
	            if (area is KeepArea {Keep: {IsPortalKeep: true}})
	            {
		            MessageToCaster("You cannot use siege weapons here (PK)!", PacketHandler.eChatType.CT_SpellResisted);
		            return false;
	            }
            }

            //Only allow one treb/catapult in the radius
            int trebSummonRadius = 500;
			foreach (GameNPC npc in Caster.GetNPCsInRadius((ushort) trebSummonRadius))
			{
				if (npc is GameSiegeCatapult)
				{
					MessageToCaster("You are too close to another trebuchet or catapult and cannot summon here!", PacketHandler.eChatType.CT_SpellResisted);
                    return false;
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
                Id_nb = "siege_trebuchet_blueprint",
                Name = "Trebuchet Blueprint",
                Level = 1,
                Object_Type = (int)eObjectType.SiegeTrebuchet,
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

            player.Out.SendMessage("You received a Trebuchet Blueprint. Use it to place a build site.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
