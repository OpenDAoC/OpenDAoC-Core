using System;
using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
	public class RockyGolem : GameNPC
	{
		private RockyGolemPortal _portal;

		#region Stats
		public override short Constitution { get => base.Constitution; set => base.Constitution = 200; }
		public override short Dexterity { get => base.Dexterity; set => base.Dexterity = 200; }
		public override short Quickness { get => base.Quickness; set => base.Quickness = 80; }
		public override short Strength { get => base.Strength; set => base.Strength = 180; }
		#endregion

		public override bool AddToWorld()
		{
			_portal?.Delete();
			_portal = null;

			Name = "rocky golem";
			Model = 114;
			Level = (byte)Util.Random(40, 42);
			Size = 100;
			MeleeDamageType = eDamageType.Crush;
			Race = 2003;
			Flags = 0;
			SetOwnBrain(new RockyGolemBrain());
			LoadedFromScript = false;
			SaveIntoDatabase();
			return base.AddToWorld();
		}

		public override void Die(GameObject killer)
		{
			base.Die(killer);
			foreach (GamePlayer player in GetPlayersInRadius(1000))
			{
				player.Out.SendSpellCastAnimation(this, 2803, 3);
				player.Out.SendMessage($"The {Name} says, \"Ahh, I feel the power of the stone... through the living rock I send you!\"", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
			}
			SpawnPortal();
		}

		private void SpawnPortal()
		{
			if (!TryGetDestinations(out var d)) return;

			_portal = new RockyGolemPortal(d.x1, d.y1, d.z1, d.h1, d.name1, d.x2, d.y2, d.z2, d.h2, d.name2);
			_portal.CurrentRegionID = CurrentRegionID;
			_portal.X = SpawnPoint.X;
			_portal.Y = SpawnPoint.Y;
			_portal.Z = SpawnPoint.Z;
			_portal.Heading = SpawnHeading;
			_portal.AddToWorld();
		}

		private bool TryGetDestinations(out (int x1, int y1, int z1, int h1, string name1, int x2, int y2, int z2, int h2, string name2) d)
		{
			switch (PackageID)
			{
				#region 1st teleports
				case "TreibhPort1a": d = (34173, 30381, 15310, 1999, "Middle Platform", 34171, 30381, 16366, 2017, "Upper Platform"); return true;
				case "TreibhPort1b": d = (34172, 30368, 14748,   16, "Lower Platform",  34171, 30381, 16366, 2017, "Upper Platform"); return true;
				case "TreibhPort1c": d = (34172, 30368, 14748,   16, "Lower Platform",  34173, 30381, 15310, 1999, "Middle Platform"); return true;
				#endregion
				#region 2nd teleports
				case "TreibhPort2a": d = (30878, 32133, 16410, 3042, "Upper Platform",  30900, 32131, 15654,  997, "Middle Platform"); return true;
				case "TreibhPort2b": d = (30876, 32132, 14492, 3058, "Lower Platform",  30900, 32131, 15654,  997, "Middle Platform"); return true;
				case "TreibhPort2c": d = (30876, 32132, 14492, 3058, "Lower Platform",  30878, 32133, 16393, 3042, "Upper Platform");  return true;
				#endregion
				#region 3rd teleports
				case "TreibhPort3a": d = (30131, 32643, 14940, 1029, "Upper Platform",  30131, 32643, 13021,  865, "Lower Platform"); return true;
				case "TreibhPort3b": d = (30112, 32645, 13980, 3018, "Middle Platform", 30131, 32643, 13021,  865, "Lower Platform"); return true;
				case "TreibhPort3c": d = (30112, 32645, 13980, 3018, "Middle Platform", 30131, 32643, 14940, 1029, "Upper Platform");  return true;
				#endregion
				default: d = default; return false;
			}
		}
	}

	public class RockyGolemPortal : GameNPC
	{
		private static readonly TimeSpan CooldownDuration = TimeSpan.FromSeconds(5);

		private readonly object _lock = new object();
		private readonly Dictionary<string, DateTime> _cooldowns = new Dictionary<string, DateTime>();
		private readonly HashSet<string> _pendingPlayers = new HashSet<string>();

		private readonly int _x1, _y1, _z1, _h1, _x2, _y2, _z2, _h2;
		private readonly string _name1, _name2;

		public RockyGolemPortal(
			int x1, int y1, int z1, int h1, string name1,
			int x2, int y2, int z2, int h2, string name2)
		{
			_x1 = x1; _y1 = y1; _z1 = z1; _h1 = h1; _name1 = name1;
			_x2 = x2; _y2 = y2; _z2 = z2; _h2 = h2; _name2 = name2;
		}

		public override bool AddToWorld()
		{
			Name = "spirit of rocky golem";
			Model = 114;
			Level = 1;
			Size = 50;
			Flags = eFlags.PEACE | eFlags.GHOST;
			LoadedFromScript = true;
			return base.AddToWorld();
		}

		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player)) return false;
			TurnTo(player, 10000);
			lock (_lock) _pendingPlayers.Add(player.InternalID);
			player.Out.SendMessage(
				$"The spirit of rocky golem beckons you.\nWhere do you wish to go?\n[{_name1}]\n[{_name2}]",
				eChatType.CT_System, eChatLoc.CL_PopupWindow);
			return true;
		}

		public override bool WhisperReceive(GameLiving source, string str)
		{
			if (source is not GamePlayer player) return base.WhisperReceive(source, str);

			bool wasPending;
			lock (_lock) wasPending = _pendingPlayers.Remove(player.InternalID);
			if (!wasPending) return base.WhisperReceive(source, str);

			if (str == _name1)      Teleport(player, _x1, _y1, _z1, _h1);
			else if (str == _name2) Teleport(player, _x2, _y2, _z2, _h2);
			else                    return base.WhisperReceive(source, str);

			return true;
		}

		private void Teleport(GamePlayer player, int x, int y, int z, int heading)
		{
			if (!player.IsAlive) return;

			lock (_lock)
			{
				if (_cooldowns.TryGetValue(player.InternalID, out DateTime last) && DateTime.UtcNow - last < CooldownDuration)
				{
					player.Out.SendMessage("The spirit's power is not yet ready for you.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return;
				}
				_cooldowns[player.InternalID] = DateTime.UtcNow;
			}

			player.MoveTo(CurrentRegionID, x, y, z, (ushort)heading);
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