using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
    [SpellHandler(eSpellType.SummonSiegeRam)]
    public class SummonSiegeRam : SpellHandler
    {
        public SummonSiegeRam(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

        public override bool StartSpell(GameLiving target)
        {
            if (!Caster.CurrentZone.IsOF || Caster.CurrentRegion.IsDungeon)
            {
                MessageToCaster("You cannot use siege weapons here!", eChatType.CT_SpellResisted);
                return false;
            }

            if (Caster is not GamePlayer player)
                return false;

            if (!player.CurrentZone.IsOF || player.CurrentRegion.IsDungeon)
            {
                MessageToCaster("You cannot use siege weapons here!", eChatType.CT_SpellResisted);
                return false;
            }

            // Overwrite the target, since this is used like a potion.
            target = Caster.TargetObject as GameLiving;

            if (target is not (GameKeepDoor or GameRelicDoor))
            {
                MessageToCaster("You need to target a door!", eChatType.CT_SpellResisted);
                return false;
            }

            if (!target.IsAttackable)
            {
                MessageToCaster("You cannot attack your target.", eChatType.CT_SpellResisted);
                return false;
            }

            if (!Caster.IsWithinRadius(target, 500))
            {
                player.Out.SendMessage($"You are too far away to attack {Caster.TargetObject.Name}", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (Caster.GetDistanceTo(target) < 200)
            {
                player.Out.SendMessage($"You are too close to attack {Caster.TargetObject.Name}", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Limit 2 Rams in a certain radius.
            int ramSummonRadius = 200;
            int ramsInRadius = 0;

            foreach (GameNPC npc in Caster.GetNPCsInRadius((ushort) ramSummonRadius))
            {
                if (npc is GameSiegeRam ram && ram.Realm == Caster.Realm)
                    ramsInRadius++;
            }

            if (ramsInRadius >= 2)
            {
                MessageToCaster("Too many rams in this area and you cannot summon another ram here!", eChatType.CT_SpellResisted);
                return false;
            }

            return base.StartSpell(target);
        }

        public override void ApplyEffectOnTarget(GameLiving target)
        {
            base.ApplyEffectOnTarget(target);

            if (Caster is not GamePlayer player)
                return;

            byte ramLevel = (byte)Spell.Damage;
            string ramName = ramLevel switch
            {
                0 => "Mini Siege Ram",
                1 => "Light Siege Ram",
                2 => "Medium Siege Ram",
                3 => "Heavy Siege Ram",
                _ => "Siege Ram"
            };

            var template = new DbItemTemplate
            {
                Id_nb = $"siege_ram_blueprint_{ramLevel}",
                Name = $"{ramName} Blueprint",
                Level = 1,
                Object_Type = (int)eObjectType.SiegeRam,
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
                SiegeLevel = ramLevel
            };

            if (!player.Inventory.AddTemplate(blueprintItem, 1, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                player.Out.SendMessage("Your inventory is full!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            player.Out.SendMessage($"You received a {ramName} Blueprint. Use it to place a build site.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public override bool CheckBeginCast(GameLiving selectedTarget)
        {
            if (selectedTarget is not (GameKeepDoor or GameRelicDoor))
            {
                MessageToCaster("You need to target a door!", eChatType.CT_SpellResisted);
                return false;
            }

            return base.CheckBeginCast(selectedTarget);
        }

        public override IList<string> DelveInfo
        {
            get
            {
                return new List<string>
                {
                    ShortDescription
                };
            }
        }
    }
}
