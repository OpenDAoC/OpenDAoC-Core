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

using System.Collections;
using System.Collections.Generic;
using DOL.Events;
using DOL.GS.PacketHandler;
using System;
using DOL.GS.API;
using static System.Runtime.InteropServices.JavaScript.JSType;
using DOL.Database;
using System.Numerics;

namespace DOL.GS.Effects
{
	public class SputinsLegacyEffect : ECSGameAbilityEffect
	{
		private GamePlayer m_player = null;

		public SputinsLegacyEffect(ECSGameEffectInitParams initParams) : base(initParams)
		{
			EffectService.RequestStartEffect(this);

		}
		public override void OnStartEffect()
		{
			base.OnStartEffect();
			GameEventMgr.AddHandler(OwnerPlayer, GameLivingEvent.Dying, new DOLEventHandler(OnDeath));
		}

		private void OnDeath(DOLEvent e, object sender, EventArgs args)
		{
			OnStopEffect();
			new SputinsLegacyRezzEffect(new ECSGameEffectInitParams(OwnerPlayer, 600000, 1, null));
		}

		public override void OnStopEffect()
		{
			base.OnStopEffect();
			GameEventMgr.RemoveHandler(OwnerPlayer, GameLivingEvent.Dying, new DOLEventHandler(OnDeath));
		}

		public override ushort Icon => 3069;
		public override string Name => "Sputins Legacy";
		public override bool HasPositiveEffect => true;

		public override List<string> DelveInfo()
		{			
			var list = new List<string>();
			list.Add($"The Healer can self rezz if they die within {Duration/1000} seconds.");
			return list;
		}
	}

	public class SputinsLegacyRezzEffect : ECSGameAbilityEffect
	{
		public SputinsLegacyRezzEffect(ECSGameEffectInitParams initParams) : base(initParams)
		{
			AllowWhileDead = true;
			EffectType = eEffect.SputinsLegacyRezz;
			EffectService.RequestStartEffect(this);
		}
		public override void OnStartEffect()
		{
			OwnerPlayer.Out.SendMessage("You are under the effects of Sputin's Legacy! You may use /resurrect or /res to revive yourself after you have been dead for at least 10 seconds!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			base.OnStartEffect();
		}
		public override void OnStopEffect()
		{
			base.OnStopEffect();
		}

		public override ushort Icon => 3069;
		public override string Name => "Sputins Legacy Pending Resurection";
		public override bool HasPositiveEffect => true;

		public override List<string> DelveInfo()
		{
			var list = new List<string>();
			list.Add($"The Healer can self rezz within {Duration / 60000} minutes using /resurrect");
			return list;
		}

		public void attemptRez()
		{
			if (OwnerPlayer.IsAlive)
			{
				OwnerPlayer.Out.SendMessage("You must be Dead in order to use Sputin's Legacy resurrection power", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (Duration - GetRemainingTimeForClient() < 10000)
			{
				OwnerPlayer.Out.SendMessage("You must be Dead for at least 10 seconds before reviving yourself", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}
			OwnerPlayer.Health = OwnerPlayer.MaxHealth / 10;
			OwnerPlayer.Mana = OwnerPlayer.MaxMana / 10;
			OwnerPlayer.Endurance = OwnerPlayer.MaxEndurance / 10;
			OwnerPlayer.StopReleaseTimer();
			OwnerPlayer.Out.SendPlayerRevive(OwnerPlayer);
			OwnerPlayer.Out.SendStatusUpdate();
			OwnerPlayer.Out.SendMessage($"You have been resurrected by Sputin's Legacy!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			OwnerPlayer.Notify(GamePlayerEvent.Revive, OwnerPlayer);
			EffectService.RequestCancelEffect(this);
		}
	}
}