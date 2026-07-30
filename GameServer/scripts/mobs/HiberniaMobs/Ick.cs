using DOL.AI.Brain;
using DOL.GS;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
	public class Ick : GameNPC
	{
		public Ick() : base() { }

		public override bool AddToWorld()
		{
			foreach (GameNPC npc in GetNPCsInRadius(5000))
			{
				if (npc != null && npc.IsAlive && npc.Brain is IckAddBrain)
					npc.RemoveFromWorld();
			}

			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(60162371);
			LoadTemplate(npcTemplate);

			SetOwnBrain(new IckBrain());
			LoadedFromScript = false;//load from database
			SaveIntoDatabase();
			return base.AddToWorld();
		}

		public override void Die(GameObject killer)
		{
			SpawnWorms();
			base.Die(killer);
		}

		private void SpawnWorms()
		{
			for (int i = 0; i < 10; i++)
			{
				IckAdd npc = new IckAdd();
				npc.X = X + Util.Random(-100, 100);
				npc.Y = Y + Util.Random(-100, 100);
				npc.Z = Z;
				npc.Heading = Heading;
				npc.CurrentRegion = CurrentRegion;
				npc.AddToWorld();
			}
		}

		public override void DealDamage(AttackData ad)
		{
			if (ad != null && ad.AttackType == AttackData.eAttackType.Spell && ad.Damage > 0 && Brain is IckBrain brain && brain.IsLeeching)
				ChangeHealth(this, eHealthChangeType.Spell, ad.Damage);

			base.DealDamage(ad);
		}
	}

	public class IckAdd : GameNPC
	{
		public IckAdd() : base() { }

		public override bool AddToWorld()
		{
			Name = "Ick worm";
			Level = (byte) Util.Random(17, 19);
			Model = 458;
			Size = 17;
			SetOwnBrain(new IckAddBrain());
			LoadedFromScript = true;
			RespawnInterval = -1;
			return base.AddToWorld();
		}
	}
}

namespace DOL.AI.Brain
{
	public class IckBrain : StandardMobBrain
	{
		private const int LIFE_LEECH_INTERVAL = 20000;

		private ECSGameTimer _lifeLeechTimer;
		private byte _normalSize;

		public IckBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 400;
			ThinkInterval = 1500;
		}

		public bool IsLeeching { get; private set; }

		public override bool Start()
		{
			if (!base.Start())
				return false;

			_lifeLeechTimer ??= new ECSGameTimer(Body, LifeLeechTick);
			_lifeLeechTimer.Start(LIFE_LEECH_INTERVAL);
			return true;
		}

		public override bool Stop()
		{
			if (!base.Stop())
				return false;

			_lifeLeechTimer?.Stop();
			_lifeLeechTimer = null;

			if (IsLeeching)
				EndLifeLeech();

			return true;
		}

		public void BroadcastMessage(string message)
		{
			foreach (GamePlayer player in Body.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
				player.Out.SendMessage(message, eChatType.CT_Broadcast, eChatLoc.CL_SystemWindow);
		}

		public override void Think()
		{
			if (IsLeeching && HasAggro && Body.TargetObject != null)
				TryCastSpell(IckDD, 100);

			base.Think();
		}

		private int LifeLeechTick(ECSGameTimer timer)
		{
			if (IsLeeching)
			{
				EndLifeLeech();
				BroadcastMessage($"{Body.Name}'s stolen life energy fades and he returns to normal.");
			}
			else if (HasAggro && Body.TargetObject != null)
			{
				BroadcastMessage($"{Body.Name} grows in size as he steals {Body.TargetObject.Name}'s life energy!");
				_normalSize = Body.Size;
				Body.Size = 50;
				IsLeeching = true;
			}

			return LIFE_LEECH_INTERVAL;
		}

		private void EndLifeLeech()
		{
			IsLeeching = false;
			Body.Size = _normalSize;
		}

		private static Spell IckDD => ScriptSpells.GetOrCreate("IckLifeDrain", 20, db =>
		{
			db.CastTime = 0;
			db.Power = 0;
			db.RecastDelay = Util.Random(5, 8);
			db.ClientEffect = 581;
			db.Icon = 581;
			db.Damage = 80;
			db.DamageType = (int) eDamageType.Body;
			db.Name = "LifeDrain";
			db.Range = 1500;
			db.SpellID = 11945;
			db.Target = eSpellTarget.ENEMY.ToString();
			db.Type = eSpellType.DirectDamageNoVariance.ToString();
			db.Uninterruptible = true;
			db.MoveCast = true;
		});
	}

	public class IckAddBrain : StandardMobBrain
	{
		public IckAddBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 1500;
			ThinkInterval = 1500;
		}
	}
}
