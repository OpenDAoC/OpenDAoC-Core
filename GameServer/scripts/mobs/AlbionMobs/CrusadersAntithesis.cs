using DOL.AI.Brain;
using DOL.GS;

namespace DOL.GS
{
	public class CrusaderAntithesis : GameEpicDungeonNPC
	{
		private const ushort DISGUISED_MODEL = 667;
		private const ushort REVEALED_MODEL = 927;
		private const eFlags DISGUISE_FLAGS = eFlags.DONTSHOWNAME | eFlags.CANTTARGET;

		private bool _disguised;

		public CrusaderAntithesis() : base() { }

		public bool IsDisguised => _disguised;

		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(50041);
			LoadTemplate(npcTemplate);

			SetOwnBrain(new CrusaderAntithesisBrain());
			return base.AddToWorld();
		}

		public void SetDisguised(bool disguised)
		{
			if (_disguised == disguised)
				return;

			_disguised = disguised;

			if (disguised)
			{
				Model = DISGUISED_MODEL;
				Flags |= DISGUISE_FLAGS;
			}
			else
			{
				Model = REVEALED_MODEL;
				Flags = (Flags & ~DISGUISE_FLAGS) | eFlags.GHOST;
			}

			BroadcastLivingEquipmentUpdate();
		}

		public override void OnAttackEnemy(AttackData ad)
		{
			if (ad != null && ad.Target != null && ad.Target.IsAlive && !IsCasting && Util.Chance(35))
				CastSpell(CrusaderDD, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));

			base.OnAttackEnemy(ad);
		}

		private static Spell CrusaderDD => ScriptSpells.GetOrCreate("CrusaderAntithesisDD", 60, db =>
		{
			db.CastTime = 0;
			db.Power = 0;
			db.RecastDelay = 3;
			db.ClientEffect = 0;
			db.Icon = 0;
			db.Damage = Util.Random(350, 450);
			db.DamageType = (int)eDamageType.Slash;
			db.Name = "Melee Swing";
			db.Range = 400;
			db.SpellID = 12016;
			db.Target = eSpellTarget.ENEMY.ToString();
			db.Type = eSpellType.DirectDamageNoVariance.ToString();
		});
	}
}

namespace DOL.AI.Brain
{
	public class CrusaderAntithesisBrain : StandardMobBrain
	{
		public CrusaderAntithesisBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 600;
			ThinkInterval = 1500;
		}

		public override void Think()
		{
			if (Body is CrusaderAntithesis crusader)
			{
				if (!HasAggro)
					crusader.SetDisguised(false);
				else if (Util.Chance(20))
					crusader.SetDisguised(!crusader.IsDisguised);
			}

			base.Think();
		}
	}
}
