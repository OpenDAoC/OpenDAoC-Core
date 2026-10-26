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
using System.Collections.Generic;
using System.Linq;

using DOL.Database;
using DOL.Events;

namespace DOL.GS.Keeps
{
	/// <summary>
	/// A keepComponent
	/// </summary>
	public class GameKeepHookPoint : Point3D
	{
		public GameKeepHookPoint(int id, GameKeepComponent component)
		{
			m_index = id;
			m_requiredHeight = component.Height;
			m_component = component;
			m_hookpointTimer = new HookpointTimer(this, this.Component);
			this.X = component.X;
			this.Y = component.Y;
			this.Z = component.Z;
			this.Heading = component.Heading;
		}

		public GameKeepHookPoint(DbKeepHookPoint dbhookPoint, GameKeepComponent component)
		{
			m_requiredHeight = dbhookPoint.Height;
			double angle = component.Keep.Heading * ((Math.PI * 2) / 360); // angle*2pi/360;
			switch (component.ComponentHeading)
			{
				case 0:
					X = (int)(component.X + Math.Cos(angle) * dbhookPoint.X + Math.Sin(angle) * dbhookPoint.Y);
					Y = (int)(component.Y - Math.Cos(angle) * dbhookPoint.Y + Math.Sin(angle) * dbhookPoint.X);
					break;
				case 1:
					X = (int)(component.X + Math.Cos(angle) * dbhookPoint.Y - Math.Sin(angle) * dbhookPoint.X);
					Y = (int)(component.Y + Math.Cos(angle) * dbhookPoint.X + Math.Sin(angle) * dbhookPoint.Y);
					break;
				case 2:
					X = (int)(component.X - Math.Cos(angle) * dbhookPoint.X - Math.Sin(angle) * dbhookPoint.Y);
					Y = (int)(component.Y + Math.Cos(angle) * dbhookPoint.Y - Math.Sin(angle) * dbhookPoint.X);
					break;
				case 3:
					X = (int)(component.X - Math.Cos(angle) * dbhookPoint.Y + Math.Sin(angle) * dbhookPoint.X);
					Y = (int)(component.Y - Math.Cos(angle) * dbhookPoint.X - Math.Sin(angle) * dbhookPoint.Y);
					break;
			}
			this.Z = component.Keep.Z + dbhookPoint.Z;
			this.Heading = (ushort)(component.Heading + dbhookPoint.Heading);
			this.m_index = dbhookPoint.HookPointID;
			this.Component = component;
			m_hookpointTimer = new HookpointTimer(this, this.Component);
		}

		#region properties

		// id <0x20=red,>0x20 - blue,>0x40 - green and yellow: 0x41(ballista),0x61(trebuchet),0x81(cauldron)
		private int m_index;
		public int ID
		{
			get { return m_index; }
			set { m_index = value; }
		}
		private HookpointTimer m_hookpointTimer;
		private readonly int m_requiredHeight;
		private DbKeepHookPointItem m_persistedItem;
		private GameKeepComponent m_component;
		public GameKeepComponent Component
		{
			get { return m_component; }
			set { m_component = value; }
		}

		public bool IsFree
		{
			get { return (m_object == null); }
		}

		public int RequiredHeight
		{
			get { return m_requiredHeight; }
		}

		public bool IsAvailable
		{
			get { return Component != null && Component.Height >= RequiredHeight; }
		}

		public DbKeepHookPointItem PersistedItem
		{
			get { return m_persistedItem; }
			set { m_persistedItem = value; }
		}

		private ushort m_heading;
		public ushort Heading
		{
			get { return m_heading; }
			set { m_heading = value; }
		}
		private GameLiving m_object;

		public GameLiving Object
		{
			get { return m_object; }
			set
			{
				m_object = value;
				if (value != null)
				{
					m_hookpointTimer.Start(1800000);//30*60*1000 = 30 min
					GameEventMgr.AddHandler(value, GameLivingEvent.Dying, new DOLEventHandler(ObjectDie));
				}
			}
		}

		#endregion

		private void ObjectDie(DOLEvent e, object sender, EventArgs arguments)
		{
			m_hookpointTimer.Start(300000);//5*60*1000 = 5 min
			GameEventMgr.RemoveHandler(m_object, GameLivingEvent.Dying, new DOLEventHandler(ObjectDie));
			DeletePersistedItem();
		}

		public void DeletePersistedItem()
		{
			DbKeepHookPointItem item = m_persistedItem;
			m_persistedItem = null;
			if (item != null)
				GameServer.Database.DeleteObject(item);
		}

		public void RemoveObject()
		{
			GameLiving objectToRemove = m_object;
			if (objectToRemove == null)
				return;

			if (objectToRemove is GameSiegeWeapon siegeWeapon)
				siegeWeapon.ReleaseControl();

			GameEventMgr.RemoveHandler(objectToRemove, GameLivingEvent.Dying, new DOLEventHandler(ObjectDie));

			if (objectToRemove is GameKeepGuard guard)
			{
				if (Component?.Keep != null)
				{
					string guardKey = null;
					foreach (KeyValuePair<string, GameKeepGuard> entry in Component.Keep.Guards)
					{
						if (ReferenceEquals(entry.Value, guard))
						{
							guardKey = entry.Key;
							break;
						}
					}

					if (guardKey != null)
						Component.Keep.Guards.Remove(guardKey);
				}

				guard.HookPoint = null;
			}

			if (objectToRemove.ObjectState != GameObject.eObjectState.Deleted)
				objectToRemove.Delete();

			m_object = null;
			DeletePersistedItem();
		}
	}

	public class HookpointTimer : ECSGameTimerWrapperBase
	{
		private GameKeepHookPoint m_hookpoint;

		public HookpointTimer(GameKeepHookPoint hookpoint, GameKeepComponent component)
			: base(component)
		{
			m_hookpoint = hookpoint;
		}

		protected override int OnTick(ECSGameTimer timer)
		{
			if (m_hookpoint.Object == null)
				return 0;

			if (m_hookpoint.Object is GameSiegeWeapon)
				(m_hookpoint.Object as GameSiegeWeapon).ReleaseControl();
			if (m_hookpoint.Object.ObjectState != GameObject.eObjectState.Deleted)
			{
				m_hookpoint.Object.Delete();
				return 300000;//5*60*1000 = 5 min
			}
			else
				m_hookpoint.Object = null;

			return 0;
		}
	}
}
