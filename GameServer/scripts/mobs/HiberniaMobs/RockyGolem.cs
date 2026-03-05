using System;
using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
	public class RockyGolem : GameNPC
	{
		private readonly Dictionary<string, DateTime> _playerTeleportCooldowns = new Dictionary<string, DateTime>();
		private const int TeleportCooldownSeconds = 5;
		private static readonly TimeSpan TeleportCooldown = TimeSpan.FromSeconds(TeleportCooldownSeconds);

		private readonly ECSGameTimer.ECSTimerCallback _teleportPlayersCallback;

		public RockyGolem()
		{
			_teleportPlayersCallback = new ECSGameTimer.ECSTimerCallback(TeleportPlayers);
		}

		// region 224 teleport platform positions
		private static readonly Point3D Port1a = new Point3D(34172, 30368, 14748); // heading 16
		private static readonly Point3D Port1b = new Point3D(34173, 30381, 15310); // heading 1999
		private static readonly Point3D Port1c = new Point3D(34171, 30381, 16366); // heading 2017
		private static readonly Point3D Port2a = new Point3D(30876, 32132, 14492); // heading 3058
		private static readonly Point3D Port2b = new Point3D(30878, 32133, 16410); // heading 3042
		private static readonly Point3D Port2c = new Point3D(30900, 32131, 15654); // heading 997
		private static readonly Point3D Port3a = new Point3D(30112, 32645, 13980); // heading 3018
		private static readonly Point3D Port3b = new Point3D(30131, 32643, 14940); // heading 1029
		private static readonly Point3D Port3c = new Point3D(30131, 32643, 13021); // heading 865

		#region Stats
		public override short Constitution { get => base.Constitution; set => base.Constitution = 200; }
		public override short Dexterity { get => base.Dexterity; set => base.Dexterity = 200; }
		public override short Quickness { get => base.Quickness; set => base.Quickness = 80; }
		public override short Strength { get => base.Strength; set => base.Strength = 180; }
		#endregion

		public override bool AddToWorld()
		{
			Name = "rocky golem";
			Model = 114;
			Level = (byte)Util.Random(40, 42);
			Size = 100;
			MeleeDamageType = eDamageType.Crush;
			Race = 2003;
			Flags = 0;
			SetOwnBrain(new RockyGolemBrain());
			LoadedFromScript = false;//load from database
			SaveIntoDatabase();
			_playerTeleportCooldowns.Clear();
			return base.AddToWorld();
		}

		public override void Die(GameObject killer)
		{
			base.Die(killer);
			BroadcastDeathEffect($"The {Name} says, \"Ahh, I feel the power of the stone... through the living rock I send you!\"");
			new ECSGameTimer(this, _teleportPlayersCallback, 1000);
		}

		private void BroadcastDeathEffect(string message)
		{
			foreach (GamePlayer player in GetPlayersInRadius(1000))
			{
				player.Out.SendSpellCastAnimation(this, 2803, 3);
				player.Out.SendMessage(message, eChatType.CT_Say, eChatLoc.CL_SystemWindow);
			}
		}

		private bool CanTeleportPlayer(GamePlayer player)
		{
			if (!_playerTeleportCooldowns.TryGetValue(player.InternalID, out DateTime lastTeleport))
				return true;
			return (DateTime.UtcNow - lastTeleport) >= TeleportCooldown;
		}

		private void DoTeleport(Point3D platform, int x, int y, int z, int heading)
		{
			foreach (GamePlayer player in GetPlayersInRadius(100))
			{
				if (player.IsAlive && player.IsWithinRadius(platform, 70) && CanTeleportPlayer(player))
				{
					player.MoveTo(CurrentRegionID, x, y, z, (ushort)heading);
					_playerTeleportCooldowns[player.InternalID] = DateTime.UtcNow;
				}
			}
		}

		private int TeleportPlayers(ECSGameTimer timer)
		{
			if (IsAlive)
				return 0;

			switch (PackageID)
			{
				#region 1st teleports
				case "TreibhPort1a":
					if (Util.Random(1, 2) == 1) DoTeleport(Port1a, 34173, 30381, 15310, 1999);
					else                        DoTeleport(Port1a, 34171, 30381, 16366, 2017);
					break;
				case "TreibhPort1b":
					if (Util.Random(1, 2) == 1) DoTeleport(Port1b, 34172, 30368, 14748,   16);
					else                        DoTeleport(Port1b, 34171, 30381, 16366, 2017);
					break;
				case "TreibhPort1c":
					if (Util.Random(1, 2) == 1) DoTeleport(Port1c, 34172, 30368, 14748,   16);
					else                        DoTeleport(Port1c, 34173, 30381, 15310, 1999);
					break;
				#endregion
				#region 2nd teleports
				case "TreibhPort2a":
					if (Util.Random(1, 2) == 1) DoTeleport(Port2a, 30878, 32133, 16410, 3042);
					else                        DoTeleport(Port2a, 30900, 32131, 15654,  997);
					break;
				case "TreibhPort2b":
					if (Util.Random(1, 2) == 1) DoTeleport(Port2b, 30876, 32132, 14492, 3058);
					else                        DoTeleport(Port2b, 30900, 32131, 15654,  997);
					break;
				case "TreibhPort2c":
					if (Util.Random(1, 2) == 1) DoTeleport(Port2c, 30876, 32132, 14492, 3058);
					else                        DoTeleport(Port2c, 30878, 32133, 16393, 3042);
					break;
				#endregion
				#region 3rd teleports
				case "TreibhPort3a":
					if (Util.Random(1, 2) == 1) DoTeleport(Port3a, 30131, 32643, 14940, 1029);
					else                        DoTeleport(Port3a, 30131, 32643, 13021,  865);
					break;
				case "TreibhPort3b":
					if (Util.Random(1, 2) == 1) DoTeleport(Port3b, 30112, 32645, 13980, 3018);
					else                        DoTeleport(Port3b, 30131, 32643, 13021,  865);
					break;
				case "TreibhPort3c":
					if (Util.Random(1, 2) == 1) DoTeleport(Port3c, 30112, 32645, 13980, 3018);
					else                        DoTeleport(Port3c, 30131, 32643, 14940, 1029);
					break;
				#endregion
			}

			new ECSGameTimer(this, _teleportPlayersCallback, 2000);
			return 0;
		}
	}
}
namespace DOL.AI.Brain
{
	public class RockyGolemBrain : StandardMobBrain
	{
		public RockyGolemBrain()
		{
			AggroLevel = 0;
			AggroRange = 400;
			ThinkInterval = 1500;
		}
	}
}