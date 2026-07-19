/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 * 
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 *
 */

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.Movement;
using DOL.GS.PacketHandler;

namespace DOL.GS.Keeps
{
	/// <summary>
	/// Class to manage the guards Positions
	/// </summary>
	public class PositionMgr
	{
		/// <summary>
		/// Gets the most usable position directly from the database
		/// </summary>
		/// <param name="guard">The guard object</param>
		/// <returns>The position object</returns>
		public static DbKeepPosition GetUsablePosition(GameKeepGuard guard)
		{
			var filterClassType = DB.Column("ClassType").IsNotEqualTo("DOL.GS.Keeps.Banner");
			var filterTemplateID = DB.Column("TemplateID").IsEqualTo(guard.TemplateID);
			var filterComponentSkin = DB.Column("ComponentSkin").IsEqualTo(guard.Component.Skin);
			var filterHeight = DB.Column("Height").IsLessOrEqualTo(guard.Component.Height);
			return DOLDB<DbKeepPosition>.SelectObjects(filterClassType.And(filterTemplateID).And(filterComponentSkin).And(filterHeight))
				.OrderByDescending(it => it.Height).FirstOrDefault();
		}

		/// <summary>
		/// Gets the most usuable position for a banner directly from the database
		/// </summary>
		/// <param name="b">The banner object</param>
		/// <returns>The position object</returns>
		public static DbKeepPosition GetUsablePosition(GameKeepBanner b)
		{
			var filterClassType = DB.Column("ClassType").IsNotEqualTo("DOL.GS.Keeps.Banner");
			var filterTemplateID = DB.Column("TemplateID").IsEqualTo(b.TemplateID);
			var filterComponentSkin = DB.Column("ComponentSkin").IsEqualTo(b.Component.Skin);
			var filterHeight = DB.Column("Height").IsLessOrEqualTo(b.Component.Height);
			return DOLDB<DbKeepPosition>.SelectObjects(filterClassType.And(filterTemplateID).And(filterComponentSkin).And(filterHeight))
				.OrderByDescending(it => it.Height).FirstOrDefault();
		}

		/// <summary>
		/// Gets the position at the exact entry from the database
		/// </summary>
		/// <param name="guard">The guard object</param>
		/// <returns>The position object</returns>
		public static DbKeepPosition GetPosition(GameKeepGuard guard)
		{
			var filterTemplateID = DB.Column("TemplateID").IsEqualTo(guard.TemplateID);
			var filterComponentSkin = DB.Column("ComponentSkin").IsEqualTo(guard.Component.Skin);
			var filterHeight = DB.Column("Height").IsLessOrEqualTo(guard.Component.Height);
			return DOLDB<DbKeepPosition>.SelectObject(filterTemplateID.And(filterComponentSkin).And(filterHeight));
		}


		public static void LoadGuardPosition(DbKeepPosition pos, GameKeepGuard guard)
		{
			LoadKeepItemPosition(pos, guard);

            guard.SpawnPoint.X = guard.X;
            guard.SpawnPoint.Y = guard.Y;
            guard.SpawnPoint.Z = guard.Z;
			guard.SpawnHeading = guard.Heading;
		}

		public static void LoadKeepItemPosition(DbKeepPosition pos, IKeepItem item)
		{
			item.CurrentRegionID = item.Component.CurrentRegionID;
			int x, y;
			LoadXY(item.Component, pos.XOff, pos.YOff, out x, out y);
			item.X = x;
			item.Y = y;

			item.Z = item.Component.Keep.Z + pos.ZOff;

			item.Heading = (ushort)(item.Component.Heading + pos.HOff);

			item.Position = pos;
		}

		/// <summary>
		/// Calculates X and Y based on component rotation and offset
		/// </summary>
		/// <param name="component">The assigned component object</param>
		/// <param name="inX">The argument X</param>
		/// <param name="inY">The argument Y</param>
		/// <param name="outX">The result X</param>
		/// <param name="outY">The result Y</param>
		public static void LoadXY(GameKeepComponent component, int inX, int inY, out int outX, out int outY)
		{
			double angle = component.Keep.Heading * ((Math.PI * 2) / 360); // angle*2pi/360;
			double C = Math.Cos(angle);
			double S = Math.Sin(angle);
			switch (component.ComponentHeading)
			{
				case 0:
					{
						outX = (int)(component.X + C * inX + S * inY);
						outY = (int)(component.Y - C * inY + S * inX);
						break;
					}
				case 1:
					{
						outX = (int)(component.X + C * inY - S * inX);
						outY = (int)(component.Y + C * inX + S * inY);
						break;
					}
				case 2:
					{
						outX = (int)(component.X - C * inX - S * inY);
						outY = (int)(component.Y + C * inY - S * inX);
						break;
					}
				case 3:
					{
						outX = (int)(component.X - C * inY + S * inX);
						outY = (int)(component.Y - C * inX - S * inY);
						break;
					}
				default:
					{
						outX = 0;
						outY = 0;
						break;
					}
			}
		}

		/// <summary>
		/// Saves X and Y offsets
		/// </summary>
		/// <param name="component">The assigned component object</param>
		/// <param name="inX">The argument X</param>
		/// <param name="inY">The argument Y</param>
		/// <param name="outX">The result X</param>
		/// <param name="outY">The result Y</param>
		public static void SaveXY(GameKeepComponent component, int inX, int inY, out int outX, out int outY)
		{
			double angle = component.Keep.Heading * ((Math.PI * 2) / 360); // angle*2pi/360;
			int gx = inX - component.X;
			int gy = inY - component.Y;
			double C = Math.Cos(angle);
			double S = Math.Sin(angle);
			switch (component.ComponentHeading)
			{
				case 0:
					{
						outX = (int)(gx * C + gy * S);
						outY = (int)(gx * S - gy * C);
						break;
					}
				case 1:
					{
						outX = (int)(gy * C - gx * S);
						outY = (int)(gx * C + gy * S);
						break;
					}
				case 2:
					{
						outX = (int)((gx * C + gy * S) / (-C * C - S * S));
						outY = (int)(gy * C - gx * S);
						break;
					}
				case 3:
					{
						outX = (int)(gx * S - gy * C);
						outY = (int)((gx * C + gy * S) / (-C * C - S * S));
						break;
					}
				default:
					{
						outX = 0;
						outY = 0;
						break;
					}
			}
		}

		/// <summary>
        /// Creates a position
		/// </summary>
		/// <param name="type"></param>
		/// <param name="height"></param>
		/// <param name="player"></param>
		/// <param name="guardID"></param>
		/// <param name="component"></param>
		/// <returns></returns>
		public static DbKeepPosition CreatePosition(Type type, int height, GamePlayer player, string guardID, GameKeepComponent component)
		{
			DbKeepPosition pos = CreatePosition(guardID, component, player);
			pos.Height = height;
			pos.ClassType = type.ToString();
			GameServer.Database.AddObject(pos);
			return pos;
		}

		/// <summary>
		/// Creates a guard patrol position
		/// </summary>
		/// <param name="guardID">The guard ID</param>
		/// <param name="component">The component object</param>
		/// <param name="player">The player object</param>
		/// <returns>The position object</returns>
		public static DbKeepPosition CreatePatrolPosition(string guardID, GameKeepComponent component, GamePlayer player, AbstractGameKeep.eKeepType keepType)
		{
			DbKeepPosition pos = CreatePosition(guardID, component, player);
			pos.Height = 0;
			pos.ClassType = "DOL.GS.Keeps.Patrol";
			pos.KeepType = (int)keepType;
			GameServer.Database.AddObject(pos);
			return pos;
		}

		/// <summary>
		/// Creates a position
		/// </summary>
		/// <param name="templateID">The template ID</param>
		/// <param name="component">The component object</param>
		/// <param name="player">The creating player object</param>
		/// <returns>The position object</returns>
		public static DbKeepPosition CreatePosition(string templateID, GameKeepComponent component, GamePlayer player)
		{
			DbKeepPosition pos = new DbKeepPosition();
			pos.ComponentSkin = component.Skin;
			pos.ComponentRotation = component.ComponentHeading;
			pos.KeepType = (int)component.Keep.KeepType;
			pos.TemplateID = templateID;
			int x, y;

			SaveXY(component, player.X, player.Y, out x, out y);
			pos.XOff = x;
			pos.YOff = y;

			pos.ZOff = player.Z - component.Z;

			pos.HOff = player.Heading - component.Heading;
			return pos;
		}

		public static void AddPosition(DbKeepPosition position)
		{
			foreach (AbstractGameKeep keep in GameServer.KeepManager.GetAllKeeps())
			{
				foreach (GameKeepComponent component in keep.KeepComponents)
				{
					DbKeepPosition[] list = component.Positions[position.TemplateID] as DbKeepPosition[];
					if (list == null)
					{
						list = new DbKeepPosition[4];
						component.Positions[position.TemplateID] = list;
					}
					//list.SetValue(position, position.Height);
					list[position.Height] = position;
				}
			}
		}

		public static void RemovePosition(DbKeepPosition position)
		{
			foreach (AbstractGameKeep keep in GameServer.KeepManager.GetAllKeeps())
			{
				foreach (GameKeepComponent component in keep.KeepComponents)
				{
					DbKeepPosition[] list = component.Positions[position.TemplateID] as DbKeepPosition[];
					if (list == null)
					{
						list = new DbKeepPosition[4];
						component.Positions[position.TemplateID] = list;
					}
					//list.SetValue(position, position.Height);
					list[position.Height] = null;
				}
			}
			GameServer.Database.DeleteObject(position);
		}

		public static void FillPositions()
		{
			foreach (AbstractGameKeep keep in GameServer.KeepManager.GetAllKeeps())
			{
				foreach (GameKeepComponent component in keep.KeepComponents)
				{
					component.LoadPositions();
					component.FillPositions();
				}
			}
		}

		private static bool KeepPositionAppliesToComponent(GameKeepComponent component, DbKeepPosition position)
		{
			if (component == null || position == null || component.Skin != position.ComponentSkin)
				return false;

			if (position.KeepType != (int)AbstractGameKeep.eKeepType.Any
				&& position.KeepType != (int)component.Keep.KeepType)
				return false;

			if (component.Skin is (int)GameKeepComponent.eComponentSkin.Keep or
				(int)GameKeepComponent.eComponentSkin.Tower or
				(int)GameKeepComponent.eComponentSkin.Gate)
				return true;

			return component.ComponentHeading == position.ComponentRotation;
		}

		/// <summary>
		/// Reloads a keep door position and replaces the already spawned doors that use it.
		/// </summary>
		/// <param name="position">The keep door position to reload.</param>
		/// <returns>The number of keep components refreshed.</returns>
		public static int ReloadKeepDoorPosition(DbKeepPosition position)
		{
			if (position == null || position.ClassType != typeof(GameKeepDoor).FullName)
				return 0;

			int refreshedComponents = 0;

			foreach (AbstractGameKeep keep in GameServer.KeepManager.GetAllKeeps())
			{
				foreach (GameKeepComponent component in keep.KeepComponents)
				{
					if (!KeepPositionAppliesToComponent(component, position))
						continue;

					if (keep.Doors.TryGetValue(position.TemplateID, out GameKeepDoor door)
						&& door.Component == component)
					{
						keep.Doors.Remove(position.TemplateID);
						DoorMgr.UnregisterDoor(door.DoorId);
						door.RemoveFromWorld();
					}

					component.LoadPositions();
					component.FillPositions();
					refreshedComponents++;
				}
			}

			return refreshedComponents;
		}

		/// <summary>
		/// Shows the confirmation dialog used to move an existing keep door position.
		/// </summary>
		public static void ShowKeepDoorPositionFixDialog(GamePlayer player, GameKeepDoor keepDoor)
		{
			if (player == null || keepDoor == null)
				return;

			player.Out.SendCustomDialog(
				"Move yourself to the correct keep-door location, then click Accept to save the keepposition and reload the live keep doors.",
				(dialogPlayer, response) => FixKeepDoorPosition(dialogPlayer, response, keepDoor));
		}

		private static void FixKeepDoorPosition(GamePlayer player, byte response, GameKeepDoor keepDoor)
		{
			if (response != 0x01)
				return;

			if (keepDoor.Position == null || keepDoor.Component == null || string.IsNullOrEmpty(keepDoor.KeepPositionID))
			{
				player.Out.SendMessage("The targeted keep door is not loaded from a keepposition.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			DbKeepPosition position = GameServer.Database.FindObjectByKey<DbKeepPosition>(keepDoor.KeepPositionID);
			if (position == null)
			{
				player.Out.SendMessage("The keepposition for this door could not be found in the database.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			SaveXY(keepDoor.Component, player.X, player.Y, out int x, out int y);
			position.XOff = x;
			position.YOff = y;
			position.ZOff = player.Z - keepDoor.Component.Z;
			position.HOff = player.Heading - keepDoor.Component.Heading;
			GameServer.Database.SaveObject(position);

			keepDoor.Position = position;
			int refreshedComponents = ReloadKeepDoorPosition(position);
			player.Out.SendMessage(
				$"Keep door position {position.ObjectId} updated and {refreshedComponents} keep component(s) reloaded live.",
				eChatType.CT_Important,
				eChatLoc.CL_SystemWindow);
		}

		/// <summary>
		/// Method to retrieve the Patrol Path from the Patrol ID and Component
		/// 
		/// We need this because we store this all using our offset system
		/// </summary>
		/// <param name="pathID">The path ID, which is the Patrol ID</param>
		/// <param name="component">The Component object</param>
		/// <returns>The Patrol path</returns>
		public static PathPoint LoadPatrolPath(string pathID, GameKeepComponent component)
		{
			SortedList sorted = new SortedList();
			pathID.Replace('\'', '/'); // we must replace the ', found no other way yet
			var dbpath = DOLDB<DbPath>.SelectObject(DB.Column("PathID").IsEqualTo(pathID));
			IList<DbPathPoint> pathpoints = null;
			EPathType pathType = EPathType.Once;

			if (dbpath != null)
			{
				pathType = (EPathType)dbpath.PathType;
			}
			if (pathpoints == null)
			{
				pathpoints = DOLDB<DbPathPoint>.SelectObjects(DB.Column("PathID").IsEqualTo(pathID));
			}

			foreach (DbPathPoint point in pathpoints)
			{
				sorted.Add(point.Step, point);
			}
			PathPoint prev = null;
			PathPoint first = null;
			for (int i = 0; i < sorted.Count; i++)
			{
				DbPathPoint pp = (DbPathPoint)sorted.GetByIndex(i);
				PathPoint p = new PathPoint(pp.X, pp.Y, pp.Z, (short) pp.MaxSpeed, pathType, pp.WaitTime, pp.TriggerName);

				int x, y;
				LoadXY(component, pp.X, pp.Y, out x, out y);
				p.X = x;
				p.Y = y;
				p.Z = component.Keep.Z + p.Z;

				if (first == null)
				{
					first = p;
				}
				p.Prev = prev;
				if (prev != null)
				{
					prev.Next = p;
				}
				prev = p;
			}
			return first;
		}

		/// <summary>
        /// Method to save the Patrol Path using the Patrol ID and the Component
		/// </summary>
		/// <param name="pathID"></param>
		/// <param name="path"></param>
		/// <param name="component"></param>
		public static void SavePatrolPath(string pathID, PathPoint path, GameKeepComponent component)
		{
			if (path == null)
				return;

			pathID.Replace('\'', '/'); // we must replace the ', found no other way yet
			GameServer.Database.DeleteObject(DOLDB<DbPath>.SelectObjects(DB.Column("PathID").IsEqualTo(pathID)));
			PathPoint root = MovementMgr.FindFirstPathPoint(path);

			//Set the current pathpoint to the rootpoint!
			path = root;
			DbPath dbp = new DbPath(pathID, EPathType.Loop);
			GameServer.Database.AddObject(dbp);

			int i = 1;
			do
			{
				DbPathPoint dbpp = new DbPathPoint(path.X, path.Y, path.Z, path.MaxSpeed, path.WaitTime, path.TriggerName);
				int x, y;
				SaveXY(component, dbpp.X, dbpp.Y, out x, out y);
				dbpp.X = x;
				dbpp.Y = y;
				dbpp.Z = dbpp.Z - component.Z;

				dbpp.Step = i++;
				dbpp.PathId = pathID;
				GameServer.Database.AddObject(dbpp);
				path = path.Next;
			} while (path != null && path != root);
		}

		public static void CreateDoor(int doorID, GamePlayer player)
		{
			int ownerKeepId = (doorID / 100000) % 1000;
			int towerNum = (doorID / 10000) % 10;
			int keepID = ownerKeepId + towerNum * 256;
			int componentID = (doorID / 100) % 100;
			int doorIndex = doorID % 10;

			AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(keepID);
			if (keep == null)
			{
				player.Out.SendMessage("Cannot create door as keep is null!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}
			GameKeepComponent component = null;
			foreach (GameKeepComponent c in keep.KeepComponents)
			{
				if (c.ID == componentID)
				{
					component = c;
					break;
				}
			}
			if (component == null)
			{
				player.Out.SendMessage("Cannot create door as component is null!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}
			DbKeepPosition pos = new DbKeepPosition();
			pos.ClassType = "DOL.GS.Keeps.GameKeepDoor";
			pos.TemplateType = doorIndex;
			pos.KeepType = (int)component.Keep.KeepType;
			pos.ComponentSkin = component.Skin;
			pos.ComponentRotation = component.ComponentHeading;
			pos.TemplateID = Guid.NewGuid().ToString();
			int x, y;

			SaveXY(component, player.X, player.Y, out x, out y);
			pos.XOff = x;
			pos.YOff = y;

			pos.ZOff = player.Z - component.Z;

			pos.HOff = player.Heading - component.Heading;

			GameServer.Database.AddObject(pos);

			FillPositions();

			player.Out.SendMessage("Added door as a position to keep.  The keep positions were reloaded live.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}
	}
}
