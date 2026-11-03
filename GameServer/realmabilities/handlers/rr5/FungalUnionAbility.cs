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
using DOL.Database;
using DOL.GS.Effects;

namespace DOL.GS.RealmAbilities
{

	public class FungalUnionAbility : TimedRealmAbility
	{
		private const int DURATION = 90000;

		public FungalUnionAbility(DbAbility dba, int level) : base(dba, level) { }


		public override void Execute(GameLiving living)
		{
			if (CheckPreconditions(living, DEAD | SITTING | MEZZED | STUNNED)) return;

			GamePlayer player = living as GamePlayer;
			if (player != null)
			{
				SendCasterSpellEffectAndCastMessage(player, 7062, true);
				ECSGameEffectFactory.Create(new(player, DURATION, 1), static (in ECSGameEffectInitParams i) => new FungalUnionEffect(i));
			}
			DisableSkill(living);
		}

		public override int GetReUseDelay(int level)
		{
			return 600;
		}
		public override int MaxLevel
		{
			get
			{
				return 1;
			}
		}

		public override int CostForUpgrade(int level)
		{
			return 5;
		}
		public override void AddEffectsInfo(IList<string> list)
		{
			list.Add("Fungal Union.");
			list.Add("");
			list.Add("Target: Self");
			list.Add($"Duration: {DURATION/1000} seconds");
			list.Add("Casting time: instant");
			list.Add($"Turns the animist into a mushroom for {DURATION / 1000} seconds. Does not break on attack.");
		}

	}
}