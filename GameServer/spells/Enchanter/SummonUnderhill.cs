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
using DOL.Language;
using DOL.GS.Realm;
using DOL.GS.PacketHandler;
using System.Text;

namespace DOL.GS.Spells
{
	/// <summary>
	/// Spell handler to summon a bonedancer pet.
	/// </summary>
	/// <author>IST</author>
	[SpellHandler(eSpellType.SummonUnderhill)]
	public class SummonUnderhill : SummonSpellHandler
	{
		public SummonUnderhill(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

		protected override GameSummonedPet GetGamePet(INpcTemplate template)
		{
			return new EnchanterUnderhillPet(template);
		}

		public override bool CheckEndCast(GameLiving selectedTarget)
		{
			if (Caster is GamePlayer && ((GamePlayer)Caster).ControlledBrain != null)
			{
                MessageToCaster(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "Summon.CheckBeginCast.AlreadyHaveaPet"), eChatType.CT_SpellResisted);
                return false;
			}
			return base.CheckEndCast(selectedTarget);
		}
	}

	public class EnchanterUnderhillPet : GameSummonedPet
	{
		private static readonly eRace[] SupportedRaces =
		{
			eRace.Elf,
			eRace.Lurikeen,
		};

		public EnchanterUnderhillPet(INpcTemplate template) : base(template)
		{
			InitializeRaceFromModel();
		}

		private void InitializeRaceFromModel()
		{
			// The template contains eight visual variants for each race:
			// models 318-333 are Lurikeen and models 334-349 are Elf.
			if (Model is >= 318 and <= 333)
				Race = (short)eRace.Lurikeen;
			else if (Model is >= 334 and <= 349)
				Race = (short)eRace.Elf;
		}

		private static string GetRaceTranslationKey(eRace race)
		{
			return race switch
			{
				eRace.Elf => "GamePlayer.PlayerRace.Male.Elf",
				eRace.Lurikeen => "GamePlayer.PlayerRace.Male.Lurikeen",
				_ => "GamePlayer.PlayerRace.Male.Elf",
			};
		}

		private static string GetRaceName(GamePlayer player, eRace race)
		{
			return LanguageMgr.GetTranslation(player.Client.Account.Language, GetRaceTranslationKey(race));
		}

		private static PlayerRace GetPlayerRace(eRace race)
		{
			return race == eRace.Lurikeen ? PlayerRace.Lurikeen : PlayerRace.Elf;
		}

		private static bool MatchesAlias(string upperText, eRace race)
		{
			return race switch
			{
				eRace.Elf => upperText == "ELF",
				eRace.Lurikeen => upperText == "LURIKEEN" || upperText == "LURI",
				_ => false,
			};
		}

		private bool TryGetRaceByWhisper(GamePlayer player, string text, out eRace selectedRace)
		{
			if (string.IsNullOrWhiteSpace(text))
			{
				selectedRace = default;
				return false;
			}

			string trimmedText = text.Trim();
			string upperText = trimmedText.ToUpperInvariant();

			for (int raceIndex = 0; raceIndex < SupportedRaces.Length; raceIndex++)
			{
				eRace race = SupportedRaces[raceIndex];
				string localizedRaceName = GetRaceName(player, race);

				if (trimmedText.Equals(localizedRaceName, System.StringComparison.OrdinalIgnoreCase) || MatchesAlias(upperText, race))
				{
					selectedRace = race;
					return true;
				}
			}

			selectedRace = default;
			return false;
		}

		private void SetPetRace(eRace race)
		{
			PlayerRace playerRace = GetPlayerRace(race);

			eGender gender = Gender == eGender.Female ? eGender.Female : eGender.Male;
			eLivingModel model = playerRace.GetModel(gender);

			if (model == eLivingModel.None)
				model = playerRace.GetModel(eGender.Male);

			if (model == eLivingModel.None)
				return;

			bool raceChanged = Race != (short)race;
			bool modelChanged = Model != (ushort)model;

			Race = (short)race;

			if (modelChanged)
				Model = (ushort)model;

			if (raceChanged || modelChanged)
			{
				foreach (GamePlayer nearbyPlayer in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
					nearbyPlayer.Out.SendModelChange(this, Model);
			}
		}

		public override bool Interact(GamePlayer player)
		{
			if (player == null || player != Owner)
				return false;

			StringBuilder message = new StringBuilder(128);
			message.Append(Name).Append(" says, \"My glamour can shift. Choose my race: ");

			for (int raceIndex = 0; raceIndex < SupportedRaces.Length; raceIndex++)
			{
				if (raceIndex > 0)
					message.Append(raceIndex == SupportedRaces.Length - 1 ? " or " : ", ");

				message.Append('[').Append(GetRaceName(player, SupportedRaces[raceIndex])).Append(']');
			}

			message.Append(".\"");
			player.Out.SendMessage(message.ToString(), eChatType.CT_Say, eChatLoc.CL_PopupWindow);
			return true;
		}

		public override bool WhisperReceive(GameLiving source, string text)
		{
			if (source is not GamePlayer player || player != Owner)
				return base.WhisperReceive(source, text);

			if (!TryGetRaceByWhisper(player, text, out eRace selectedRace))
				return base.WhisperReceive(source, text);

			SetPetRace(selectedRace);
			player.Out.SendMessage($"{Name} says, \"I now bear the {GetRaceName(player, selectedRace)} form.\"", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
			return true;
		}
	}
}
