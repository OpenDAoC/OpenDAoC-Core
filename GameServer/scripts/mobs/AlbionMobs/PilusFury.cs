using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.PlayerClass;

namespace DOL.GS
{
	public class PilusFury : GameNPC
	{
		public PilusFury() : base() { }
		#region Stats
		public override short Intelligence { get => base.Intelligence; set => base.Intelligence = 200; }
		public override short Dexterity { get => base.Dexterity; set => base.Dexterity = 200; }
		#endregion
		private List<GameNPC> _emitters = new();
		public override bool AddToWorld()
		{
			Name = "Pilus' Fury";
			Model = 665;
			Level = (byte)Util.Random(65, 70);
			Size = 50;
			Flags = eFlags.CANTTARGET | eFlags.DONTSHOWNAME | eFlags.FLYING;
			MaxSpeedBase = 0;
			RespawnInterval = -1;

			PilusFuryBrain sbrain = new PilusFuryBrain();
			SetOwnBrain(sbrain);
			LoadedFromScript = true;
			bool success = base.AddToWorld();
			if (success)
			{
				int[] hallY = { 41800, 40850, 39900, 38950, 38000 };
				foreach (int y in hallY)
				{
					PilusFuryEmitter emitter = new PilusFuryEmitter();
					emitter.X = 33370;
					emitter.Y = y;
					emitter.Z = 15007;
					emitter.Heading = 0;
					emitter.CurrentRegion = CurrentRegion;
					_emitters.Add(emitter);
					emitter.AddToWorld();
				}
			}
			return success;
		}
		public override bool RemoveFromWorld()
		{
			foreach (GameNPC emitter in _emitters)
				emitter.RemoveFromWorld();
			_emitters.Clear();
			return base.RemoveFromWorld();
		}
		public override bool IsVisibleToPlayers => true;
	}

	public class PilusFuryEmitter : GameNPC
	{
		public PilusFuryEmitter() : base() { }
		public override bool AddToWorld()
		{
			Name = "Pilus' Fury";
			Model = 665;
			Level = 50;
			Size = 30;
			Flags = eFlags.CANTTARGET | eFlags.DONTSHOWNAME | eFlags.FLYING;
			MaxSpeedBase = 0;
			RespawnInterval = -1;
			LoadedFromScript = true;
			bool success = base.AddToWorld();
			if (success)
			{
				new ECSGameTimer(this, new ECSGameTimer.ECSTimerCallback(Show_Effect), 500);
			}
			return success;
		}

		protected int Show_Effect(ECSGameTimer timer)
		{
			if (IsAlive)
			{
				foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
					player.Out.SendSpellEffectAnimation(this, this, 5700, 0, false, 0x01);

				return 4000;
			}

			return 0;
		}
	}
}
namespace DOL.AI.Brain
{
	public class PilusFuryBrain : APlayerVicinityBrain
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

		public PilusFuryBrain() : base()
		{
			ThinkInterval = 1500;
		}

		List<GameLiving> DD_Enemys = new List<GameLiving>();
		private long _nextDamageTick;

		public override void Think()
		{
			if(Body.IsAlive)
			{
				foreach(GamePlayer player in Body.GetPlayersInRadius(10000))
	            {
		            HandlePlayerCheck(player);
	            }
				foreach(GameNPC npc in Body.GetNPCsInRadius(10000))
				{
					HandleNpcCheck(npc);
				}

				if (DD_Enemys.Count > 0 && GameLoop.GameLoopTime >= _nextDamageTick)
				{
					foreach (GameLiving target in DD_Enemys)
					{
						if (target.IsAlive)
							ScriptMgr.CreateSpellHandler(Body, TrapDD, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells))?.StartSpell(target);
					}

					_nextDamageTick = GameLoop.GameLoopTime + 6000;
				}
			}
		}

		private void HandlePlayerCheck(GamePlayer player)
		{
			NecromancerPet necroPet = player.CharacterClass is ClassDisciple ? player.ControlledBrain?.Body as NecromancerPet : null;

			if (player.Client.Account.PrivLevel != 1 || !player.IsAlive)
			{
				if (necroPet != null)
					DD_Enemys.Remove(necroPet);
				else
					DD_Enemys.Remove(player);

				return;
			}

			if (necroPet != null)
			{
				HandleNpcCheck(necroPet);
				return;
			}

			if (IsInTrapZone(player))
			{
				if (AddTarget(player))
					SendWarning(player);
			}
			else
				DD_Enemys.Remove(player);
		}

		private void SendWarning(GamePlayer player)
		{
			player.Out.SendMessage("Fiery smoke begins to seep through the cracks in the floor!",
				eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage("Fiery smoke begins to seep through the cracks in the floor!",
				eChatType.CT_Broadcast, eChatLoc.CL_ChatWindow);
			player.Out.SendMessage("Amminus Pilus commands the fires that rage beneath this hall.",
				eChatType.CT_Broadcast, eChatLoc.CL_ChatWindow);
		}

		private void HandleNpcCheck(GameNPC npc)
		{
			if (npc is not GameSummonedPet pet)
				return;

			if (!pet.IsAlive)
			{
				DD_Enemys.Remove(pet);
				return;
			}

			bool isEnemy = IsInTrapZone(pet);

			if (isEnemy && pet.Owner is GamePlayer playerOwner && playerOwner.IsAlive && playerOwner.Client.Account.PrivLevel != 1)
				isEnemy = false;

			if (!isEnemy)
				DD_Enemys.Remove(pet);
			else if (AddTarget(pet) && pet.Owner is GamePlayer owner)
				SendWarning(owner);
		}

		private bool IsInTrapZone(GameLiving living)
		{
			if (System.Math.Abs(living.Z - 15007) > 300)
				return false;

			const double ax = 33374, ay = 42009, bx = 33365, by = 37667;
			double dx = bx - ax;
			double dy = by - ay;
			double t = System.Math.Clamp(((living.X - ax) * dx + (living.Y - ay) * dy) / (dx * dx + dy * dy), 0.0, 1.0);
			double distX = living.X - (ax + t * dx);
			double distY = living.Y - (ay + t * dy);

			return System.Math.Sqrt(distX * distX + distY * distY) <= 300;
		}

		private bool AddTarget(GameLiving living)
		{
			if (DD_Enemys.Contains(living))
				return false;

			if (DD_Enemys.Count == 0)
				_nextDamageTick = GameLoop.GameLoopTime + 5000;

			DD_Enemys.Add(living);
			return true;
		}

		#region Spell
		private Spell m_trapDD;
		private Spell TrapDD
		{
			get
			{
				if (m_trapDD == null)
				{
					DbSpell spell = new DbSpell();
					spell.AllowAdd = false;
					spell.CastTime = 0;
					spell.RecastDelay = 0;
					spell.Power = 0;
					spell.ClientEffect = 5700;
					spell.Icon = 5700;
					spell.Damage = 50;
					spell.DamageType = (int)eDamageType.Heat;
					spell.Name = "Pilus' Fury";
					spell.Range = 10000;
					spell.SpellID = 11946;
					spell.Target = eSpellTarget.ENEMY.ToString();
					spell.Type = eSpellType.DirectDamage.ToString();
					spell.Uninterruptible = true;
					m_trapDD = new Spell(spell, 50);
				}
				return m_trapDD;
			}
		}
		#endregion
	}
}

