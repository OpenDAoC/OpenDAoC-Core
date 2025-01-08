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

namespace DOL.GS
{
    /// <summary>
    /// Flags applicables to an item
    /// </summary>
    public enum eItemFlags
	{
        CannotBeSoldToMerchants = 1, // 1
        CannotBeDestroyed = 1 << 1, // 2
        CannotBeTradedToOtherPlayers = 1 << 2, // 4
        CannotBeDropped = 1 << 3, // 8
        CanBeDroppedAsLoot = 1 << 4, // 16
        MinusTwoSpeedApplication = 1 << 5, // 32
        MinusOneSpeedApplication = 1 << 6, // 64
        NoSpeedApplication = 1 << 7, // 128
        PlusOneSpeedApplication = 1 << 8, // 256
        PlusTwoSpeedApplication = 1 << 9, // 512
        
	}
}
