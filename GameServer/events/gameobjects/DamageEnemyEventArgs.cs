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
using DOL.GS;

namespace DOL.Events
{
	/// <summary>
	/// Holds the arguments for the DamageEnemy event of GameLivings
	/// </summary>
	public class DamageEnemyEventArgs : EventArgs
	{
		/// <summary>
		/// The enemy that was damaged
		/// </summary>
		private readonly GameLiving m_target;

		/// <summary>
		/// The type of damage dealt
		/// </summary>
		private readonly eDamageType m_damageType;

		/// <summary>
		/// The amount of damage dealt
		/// </summary>
		private readonly int m_damageAmount;

		/// <summary>
		/// The critical amount of damage dealt
		/// </summary>
		private readonly int m_criticalAmount;

		/// <summary>
		/// Constructs a new DamageEnemyEventArgs
		/// </summary>
		/// <param name="target">The enemy that was damaged</param>
		/// <param name="damageType">The type of damage dealt</param>
		/// <param name="damageAmount">The amount of damage dealt</param>
		/// <param name="criticalAmount">The critical amount of damage dealt</param>
		public DamageEnemyEventArgs(GameLiving target, eDamageType damageType, int damageAmount, int criticalAmount)
		{
			m_target = target;
			m_damageType = damageType;
			m_damageAmount = damageAmount;
			m_criticalAmount = criticalAmount;
		}

		/// <summary>
		/// Gets the enemy that was damaged
		/// </summary>
		public GameLiving Target
		{
			get { return m_target; }
		}

		/// <summary>
		/// Gets the type of damage dealt
		/// </summary>
		public eDamageType DamageType
		{
			get { return m_damageType; }
		}

		/// <summary>
		/// Gets the amount of damage dealt
		/// </summary>
		public int DamageAmount
		{
			get { return m_damageAmount; }
		}

		/// <summary>
		/// Gets the critical amount of damage dealt
		/// </summary>
		public int CriticalAmount
		{
			get { return m_criticalAmount; }
		}
	}
} 