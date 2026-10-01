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
	[SpellHandler(eSpellType.SummonSpiritFighter)]
	public class SummonSpiritFighter : SummonSpellHandler
	{
		public SummonSpiritFighter(GameLiving caster, Spell spell, SpellLine line)
			: base(caster, spell, line)
		{
		}

		protected override GameSummonedPet GetGamePet(INpcTemplate template)
		{
			return new SpiritmasterFighterPet(template);
		}

		public override bool CheckEndCast(GameLiving selectedTarget)
		{
			if(Caster is GamePlayer && ((GamePlayer)Caster).ControlledBrain != null)
			{
                MessageToCaster(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "Summon.CheckBeginCast.AlreadyHaveaPet"), eChatType.CT_SpellResisted);
                return false;
			}
			return base.CheckEndCast(selectedTarget);
		}
	}

	public class SpiritmasterFighterPet : GameSummonedPet
	{
		private static readonly eRace[] SupportedRaces =
		{
			eRace.Norseman,
			eRace.Kobold,
			eRace.Dwarf,
			eRace.Troll,
			eRace.Valkyn,
		};

		public SpiritmasterFighterPet(INpcTemplate template) : base(template)
		{
			InitializeRaceFromModel();
		}

		private void InitializeRaceFromModel()
		{
			Race = Model switch
			{
				(ushort)eLivingModel.NorseMale or (ushort)eLivingModel.NorseFemale => (short)eRace.Norseman,
				(ushort)eLivingModel.KoboldMale or (ushort)eLivingModel.KoboldFemale => (short)eRace.Kobold,
				(ushort)eLivingModel.DwarfMale or (ushort)eLivingModel.DwarfFemale => (short)eRace.Dwarf,
				(ushort)eLivingModel.TrollMale or (ushort)eLivingModel.TrollFemale => (short)eRace.Troll,
				(ushort)eLivingModel.ValkynMale or (ushort)eLivingModel.ValkynFemale => (short)eRace.Valkyn,
				_ => Race,
			};
		}

		private static string GetRaceTranslationKey(eRace race)
		{
			return race switch
			{
				eRace.Norseman => "GamePlayer.PlayerRace.Male.Norseman",
				eRace.Kobold => "GamePlayer.PlayerRace.Male.Kobold",
				eRace.Dwarf => "GamePlayer.PlayerRace.Male.Dwarf",
				eRace.Troll => "GamePlayer.PlayerRace.Male.Troll",
				eRace.Valkyn => "GamePlayer.PlayerRace.Male.Valkyn",
				_ => "GamePlayer.PlayerRace.Male.Norseman",
			};
		}

		private static string GetRaceName(GamePlayer player, eRace race)
		{
			return LanguageMgr.GetTranslation(player.Client.Account.Language, GetRaceTranslationKey(race));
		}

		private static PlayerRace GetPlayerRace(eRace race)
		{
			return race switch
			{
				eRace.Kobold => PlayerRace.Kobold,
				eRace.Dwarf => PlayerRace.Dwarf,
				eRace.Troll => PlayerRace.Troll,
				eRace.Valkyn => PlayerRace.Valkyn,
				_ => PlayerRace.Norseman,
			};
		}

		private static bool MatchesAlias(string upperText, eRace race)
		{
			return race switch
			{
				eRace.Norseman => upperText == "NORSE" || upperText == "NORSEMAN",
				eRace.Kobold => upperText == "KOBOLD",
				eRace.Dwarf => upperText == "DWARF",
				eRace.Troll => upperText == "TROLL",
				eRace.Valkyn => upperText == "VALKYN",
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

			StringBuilder message = new StringBuilder(144);
			message.Append(Name).Append(" says, \"I can change my battle form. Choose my race: ");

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
