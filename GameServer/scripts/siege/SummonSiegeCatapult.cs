using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
    [SpellHandler(eSpellType.SummonSiegeCatapult)]
    public class SummonSiegeCatapult : SpellHandler
    {
	    public SummonSiegeCatapult(GameLiving caster, Spell spell, SpellLine line)
            : base(caster, spell, line) { }

        public override bool StartSpell(GameLiving target)
        {
            if (!Caster.CurrentZone.IsOF || Caster.CurrentRegion.IsDungeon)
            {
			    MessageToCaster("You cannot use siege weapons here!", eChatType.CT_SpellResisted);
			    return false;
		    }

            foreach (AbstractArea area in Caster.CurrentAreas)
            {
	            if (area is KeepArea keepArea)
	            {
		            if (keepArea.Keep.IsPortalKeep)
		            {
			            MessageToCaster("You cannot use siege weapons here (PK)!", eChatType.CT_SpellResisted);
			            return false;
		            }
	            }
            }

            ushort catapultSummonRadius = 500;
			foreach (GameNPC npc in Caster.GetNPCsInRadius(catapultSummonRadius))
			{
				if (npc is GameSiegeCatapult)
				{
					MessageToCaster("You are too close to another trebuchet or catapult and cannot summon here!", eChatType.CT_SpellResisted);
                    return false;
				}
			}

            return base.StartSpell(target);
        }

	    public override void ApplyEffectOnTarget(GameLiving target)
        {
	        if (!Caster.CurrentZone.IsOF || Caster.CurrentRegion.IsDungeon){
		        MessageToCaster("You cannot use siege weapons here!", eChatType.CT_SpellResisted);
		        return;
	        }

            base.ApplyEffectOnTarget(target);

            if (Caster is not GamePlayer player)
                return;

            var blueprintItem = GameSiegeBlueprint.Create(eObjectType.SiegeCatapult);

            if (!player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, blueprintItem))
            {
                player.Out.SendMessage("Your inventory is full!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            player.Out.SendMessage($"You received a {blueprintItem.Name}. Use it to place a build site.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public override bool CheckBeginCast(GameLiving selectedTarget)
        {
	        if (!Caster.CurrentZone.IsOF || Caster.CurrentRegion.IsDungeon){
		        MessageToCaster("You cannot use siege weapons here!", eChatType.CT_SpellResisted);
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