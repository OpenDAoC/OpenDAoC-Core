using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;

namespace DOL.GS
{
	public class KoalinthElder : GameNPC
	{
		public KoalinthElder() : base() { }

		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(60162943);
			LoadTemplate(npcTemplate);

			KoalinthElderBrain sbrain = new KoalinthElderBrain();
			SetOwnBrain(sbrain);
			LoadedFromScript = false;//load from database
			SaveIntoDatabase();
			base.AddToWorld();
			return true;
		}
	}
}
namespace DOL.AI.Brain
{
	public class KoalinthElderBrain : StandardMobBrain
	{
		public KoalinthElderBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 300;
			ThinkInterval = 1000;
		}
		public override void Think()
		{
			if (HasAggro && Body.TargetObject != null)
			{
				PullFriends("KoalinthElderBaf", 1500);
				TryCastSpell(KoalinthElder_HasteDebuff, 25, eEffect.MeleeHasteDebuff);
			}
			base.Think();
		}
		#region Spells
		private static Spell KoalinthElder_HasteDebuff => ScriptSpells.GetOrCreate("KoalinthElderHaste", 13, db =>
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
			db.SpellID = 11971;
			db.Target = eSpellTarget.ENEMY.ToString();
			db.Type = eSpellType.CombatSpeedDebuff.ToString();
			db.DamageType = (int)eDamageType.Body;
		});
		#endregion
	}
}
