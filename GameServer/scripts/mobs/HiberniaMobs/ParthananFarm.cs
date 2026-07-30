using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.GS;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
	public abstract class ParthananFarmController : GameNPC
	{
		public abstract string FarmId { get; }

		public override bool IsVisibleToPlayers => true;

		public override bool AddToWorld()
		{
			Name = "Parthanan Farm Controller";
			GuildName = "DO NOT REMOVE";
			Level = 50;
			Model = 665;
			RespawnInterval = 5000;
			Flags = (eFlags) 28;

			SetOwnBrain(new ParthananFarmBrain());
			base.AddToWorld();
			return true;
		}
	}

	public class ParthananFarmController1 : ParthananFarmController
	{
		public override string FarmId => "LoughDerg";
	}

	public class ParthananFarmController2 : ParthananFarmController
	{
		public override string FarmId => "Connacht";
	}

	public class ParthananFarmController2b : ParthananFarmController
	{
		public override string FarmId => "Connacht2";
	}

	public class ParthananFarmController3 : ParthananFarmController
	{
		public override string FarmId => "LoughGur";
	}

	public class ParthananFarmController3b : ParthananFarmController
	{
		public override string FarmId => "LoughGur2";
	}

	public class Parthanan : HideableNpc
	{
		public Parthanan() : base() { }

		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(60164845);
			LoadTemplate(npcTemplate);

			SetOwnBrain(new ParthananBrain());
			LoadedFromScript = false;//load from database
			SaveIntoDatabase();
			base.AddToWorld();
			return true;
		}

		public override void Die(GameObject killer)
		{
			(Brain as ParthananBrain)?.Farm?.OnTrashDied(this);
			base.Die(killer);
		}
	}

	public class AmalgamateParthanan : GameNPC
	{
		public ParthananFarmBrain Farm;

		public AmalgamateParthanan() : base() { }

		public override int MaxHealth => 3000;

		public override bool AddToWorld()
		{
			INpcTemplate npcTemplate = NpcTemplateMgr.GetTemplate(60157792);
			LoadTemplate(npcTemplate);

			SetOwnBrain(new AmalgamateParthananBrain());
			LoadedFromScript = true;
			RespawnInterval = -1;
			bool success = base.AddToWorld();

			if (success)
				new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(SacrificeEffect), 500);

			return success;
		}

		public override void StartAttack(GameObject target)
		{
			if (Farm?.IsSacrificing == true)
				return;

			base.StartAttack(target);
		}

		public override bool HasAbility(string keyName)
		{
			if (IsAlive && keyName == GS.Abilities.CCImmunity)
				return true;

			if (IsAlive && keyName == GS.Abilities.DamageImmunity && Farm?.IsSacrificing == true)
				return true;

			return base.HasAbility(keyName);
		}

		public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
		{
			if (IsImmuneTo(source, damageType))
			{
				GetPlayerSource(source)?.Out.SendMessage(Name + " is immune to this form of attack!", eChatType.CT_SpellResisted, eChatLoc.CL_ChatWindow);
				base.TakeDamage(source, damageType, 0, 0);
				return;
			}

			base.TakeDamage(source, damageType, damageAmount, criticalAmount);
		}

		public override void Die(GameObject killer)
		{
			Farm?.OnBossDied();
			base.Die(killer);
		}

		private static bool IsImmuneTo(GameObject source, eDamageType damageType)
		{
			if (damageType is not eDamageType.Crush and not eDamageType.Slash and not eDamageType.Thrust)
				return true;

			if (source is GamePlayer player)
				return player.ActiveWeapon != null && (player.ActiveWeapon.Object_Type == (int) eObjectType.RecurveBow || player.ActiveWeapon.Object_Type == (int) eObjectType.Fired);

			return source is GameNPC npc && npc.ActiveWeaponSlot is eActiveWeaponSlot.Distance;
		}

		private static GamePlayer GetPlayerSource(GameObject source)
		{
			if (source is GamePlayer player)
				return player;

			if (source is GameNPC npc && npc.Brain is IControlledBrain brain)
				return brain.GetPlayerOwner();

			return null;
		}

		private int SacrificeEffect(ECSGameTimer timer)
		{
			if (!IsAlive)
				return 0;

			if (Farm?.IsSacrificing == true)
			{
				foreach (GamePlayer player in GetPlayersInRadius(10000))
					player.Out.SendSpellCastAnimation(this, 2909, 1);

				return 1500;
			}

			foreach (GamePlayer player in GetPlayersInRadius(10000))
				player.Out.SendSpellEffectAnimation(this, this, 6159, 0, false, 0x01);

			return 0;
		}
	}
}

namespace DOL.AI.Brain
{
	public class ParthananFarmBrain : APlayerVicinityBrain
	{
		private const int GATHER_RADIUS = 3000;
		private const int REQUIRED_WALKERS = 5;

		private enum eFarmState
		{
			Counting,
			Sacrificing,
			BossUp
		}

		private eFarmState _state = eFarmState.Counting;
		private HashSet<GameNPC> _walkers = new();
		private AmalgamateParthanan _boss;
		private int _gathered;
		private int _kills;
		private int _threshold = Util.Random(60, 120);

		public ParthananFarmBrain() : base()
		{
			ThinkInterval = 1000;
		}

		public string FarmId => ((ParthananFarmController) Body).FarmId;
		public string TrashPackageId => "Parthanan" + FarmId;
		public string BossPackageId => "ParthananBoss" + FarmId;
		public bool IsSacrificing => _state is eFarmState.Sacrificing;
		public bool IsBossUp => _state is eFarmState.BossUp;

		public bool IsWalker(GameNPC npc)
		{
			return _walkers.Contains(npc);
		}

		public void OnTrashDied(GameNPC npc)
		{
			if (_state is eFarmState.Sacrificing)
			{
				_walkers.Remove(npc);
				return;
			}

			_kills++;
		}

		public void OnBossDied()
		{
			_boss = null;
			_walkers.Clear();
			_gathered = 0;
			_threshold = Util.Random(60, 120);
			_state = eFarmState.Counting;
		}

		public override void Think()
		{
			switch (_state)
			{
				case eFarmState.Counting:
				{
					if (_kills >= _threshold)
						_state = eFarmState.Sacrificing;

					break;
				}
				case eFarmState.Sacrificing:
				{
					if (_boss == null)
					{
						foreach (GameNPC npc in Body.GetNPCsInRadius(GATHER_RADIUS))
						{
							if (npc.IsAlive && npc.Brain is ParthananBrain && npc.PackageID == TrashPackageId && !npc.InCombat && _walkers.Add(npc))
								_gathered++;
						}
					}

					if (_gathered >= REQUIRED_WALKERS && _boss == null)
						SpawnBoss();

					if (_boss != null && _walkers.Count == 0)
						_state = eFarmState.BossUp;

					break;
				}
				case eFarmState.BossUp:
				{
					if (_boss == null || _boss.ObjectState is not GameObject.eObjectState.Active)
						OnBossDied();

					break;
				}
			}
		}

		private void SpawnBoss()
		{
			AmalgamateParthanan boss = new();
			boss.X = Body.X;
			boss.Y = Body.Y;
			boss.Z = Body.Z;
			boss.Heading = Body.Heading;
			boss.CurrentRegion = Body.CurrentRegion;
			boss.PackageID = BossPackageId;
			boss.Farm = this;
			boss.AddToWorld();
			_boss = boss;
			_kills = 0;
		}
	}

	public class ParthananBrain : StandardMobBrain
	{
		private const int SACRIFICE_ARRIVAL_RADIUS = 50;

		private ParthananFarmBrain _farm;

		public ParthananBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 500;
			ThinkInterval = 1500;
		}

		public ParthananFarmBrain Farm => _farm;

		public override void AttackMostWanted()
		{
			if (_farm != null && _farm.IsWalker(Body))
				return;

			base.AttackMostWanted();
		}

		public override void Think()
		{
			if (Body.IsAlive && !Body.IsControlledNPC(Body))
			{
				ParthananFarmBrain farm = ResolveFarm();

				if (farm != null)
				{
					if (Body is HideableNpc hideable)
						hideable.SetHidden(farm.IsBossUp && !Body.InCombat);

					if (farm.IsWalker(Body))
					{
						if (HasAggro)
							ClearAggroList();

						Body.StopAttack();

						if (!Body.IsWithinRadius(farm.Body, SACRIFICE_ARRIVAL_RADIUS))
							Body.WalkTo(farm.Body, Body.MaxSpeedBase);
						else
							Body.Die(farm.Body);

						return;
					}
				}
			}

			base.Think();
		}

		private ParthananFarmBrain ResolveFarm()
		{
			if (_farm != null)
				return _farm;

			foreach (GameNPC npc in Body.GetNPCsInRadius(5000))
			{
				if (npc.Brain is ParthananFarmBrain farm && farm.TrashPackageId == Body.PackageID)
				{
					_farm = farm;
					break;
				}
			}

			return _farm;
		}
	}

	public class AmalgamateParthananBrain : StandardMobBrain
	{
		public AmalgamateParthananBrain() : base()
		{
			AggroLevel = 100;
			AggroRange = 500;
			ThinkInterval = 1500;
		}
	}
}
