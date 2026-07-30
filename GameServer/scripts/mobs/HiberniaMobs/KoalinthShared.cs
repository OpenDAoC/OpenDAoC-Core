using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;

namespace DOL.GS
{
	public abstract class KoalinthNpc : GameNPC
	{
		public KoalinthNpc() : base() { }

		protected abstract int TemplateId { get; }
		protected abstract StandardMobBrain CreateBrain();

		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(TemplateId);
			LoadTemplate(npcTemplate);

			SetOwnBrain(CreateBrain());
			LoadedFromScript = false;//load from database
			SaveIntoDatabase();
			return base.AddToWorld();
		}
	}
}
namespace DOL.AI.Brain
{
	public abstract class KoalinthBrain : StandardMobBrain
	{
		public KoalinthBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 300;
		}

		protected abstract string BafPackageId { get; }
		protected abstract Spell HasteDebuff { get; }

		public override void Think()
		{
			if (HasAggro && Body.TargetObject != null)
			{
				PullFriends(BafPackageId, 1500);
				TryCastSpell(HasteDebuff, 25, eEffect.MeleeHasteDebuff);
			}
			base.Think();
		}

		protected static Spell CreateHasteDebuff(string cacheKey, int spellId)
		{
			return ScriptSpells.GetOrCreate(cacheKey, 13, db =>
			{
				db.CastTime = 0;
				db.RecastDelay = 7;
				db.Power = 6;
				db.Duration = 45;
				db.ClientEffect = 723;
				db.Icon = 723;
				db.Name = "Inflict Suffering";
				db.Description = "Target's attack speed reduced by 17%.";
				db.Range = 1500;
				db.Value = 17;
				db.SpellID = spellId;
				db.Target = eSpellTarget.ENEMY.ToString();
				db.Type = eSpellType.CombatSpeedDebuff.ToString();
				db.DamageType = (int)eDamageType.Body;
			});
		}
	}
}
