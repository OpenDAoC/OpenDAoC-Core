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
using DOL.GS.PacketHandler;
using System.Text;

namespace DOL.GS.Spells
{
	/// <summary>
	/// Spell handler to summon a bonedancer pet.
	/// </summary>
	/// <author>IST</author>
	[SpellHandler(eSpellType.SummonDruidPet)]
	public class SummonDruidPet : SummonSpellHandler
	{
		public SummonDruidPet(GameLiving caster, Spell spell, SpellLine line)
			: base(caster, spell, line) { }

		protected override GameSummonedPet GetGamePet(INpcTemplate template)
		{
			return new DruidNaturePet(template);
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

	public class DruidNaturePet : GameSummonedPet
	{
		private static readonly string[] FormNameWords =
		{
			"wolf",
			"lynx",
			"tree",
			"bear",
		};

		private readonly struct FormOption
		{
			public readonly string Name;
			public readonly ushort Model;
			public readonly short Race;
			public readonly ushort BodyType;

			public FormOption(string name, ushort model, short race, ushort bodyType)
			{
				Name = name;
				Model = model;
				Race = race;
				BodyType = bodyType;
			}
		}

		private static readonly FormOption[] SupportedForms =
		{
			new("Wolf", 102, 2000, 1),
			new("Lynx", 133, 2000, 1),
			new("Tree", 1910, 2006, 8),
			new("Bear", 101, 2000, 1),
		};

		public DruidNaturePet(INpcTemplate template) : base(template)
		{
			InitializeFormFromModel();
		}

		private void InitializeFormFromModel()
		{
			for (int formIndex = 0; formIndex < SupportedForms.Length; formIndex++)
			{
				FormOption form = SupportedForms[formIndex];
				if (Model != form.Model)
					continue;

				Race = form.Race;
				BodyType = form.BodyType;
				return;
			}
		}

		private static bool TryGetFormByWhisper(string text, out FormOption selectedForm)
		{
			if (string.IsNullOrWhiteSpace(text))
			{
				selectedForm = default;
				return false;
			}

			switch (text.Trim().ToUpperInvariant())
			{
				case "WOLF":
					selectedForm = SupportedForms[0];
					return true;
				case "LYNX":
					selectedForm = SupportedForms[1];
					return true;
				case "TREE":
				case "SPIRIT":
					selectedForm = SupportedForms[2];
					return true;
				case "BEAR":
					selectedForm = SupportedForms[3];
					return true;
				default:
					selectedForm = default;
					return false;
			}
		}

		private void SetPetForm(FormOption form)
		{
			bool raceChanged = Race != form.Race;
			bool bodyTypeChanged = BodyType != form.BodyType;
			bool modelChanged = Model != form.Model;
			string updatedName = ReplaceFormWordInName(Name, form.Name);
			bool nameChanged = !string.Equals(Name, updatedName, System.StringComparison.Ordinal);

			Race = form.Race;
			BodyType = form.BodyType;
			Model = form.Model;

			if (nameChanged)
				Name = updatedName;
			else if (raceChanged || bodyTypeChanged || modelChanged)
			{
				foreach (GamePlayer nearbyPlayer in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
					nearbyPlayer.Out.SendModelChange(this, Model);
			}
		}

		private static int IndexOfWordIgnoreCase(string text, string word)
		{
			int start = 0;

			while (start < text.Length)
			{
				int index = text.IndexOf(word, start, System.StringComparison.OrdinalIgnoreCase);
				if (index < 0)
					return -1;

				bool startBoundary = index == 0 || !char.IsLetter(text[index - 1]);
				int end = index + word.Length;
				bool endBoundary = end == text.Length || !char.IsLetter(text[end]);

				if (startBoundary && endBoundary)
					return index;

				start = index + 1;
			}

			return -1;
		}

		private static string ReplaceFormWordInName(string currentName, string formName)
		{
			string replacement = formName.ToLowerInvariant();

			if (string.IsNullOrWhiteSpace(currentName))
				return replacement;

			for (int i = 0; i < FormNameWords.Length; i++)
			{
				string word = FormNameWords[i];
				int wordIndex = IndexOfWordIgnoreCase(currentName, word);
				if (wordIndex >= 0)
					return currentName.Substring(0, wordIndex) + replacement + currentName.Substring(wordIndex + word.Length);
			}

			return currentName;
		}

		private void SendFormSelectionPopup(GamePlayer player)
		{
			StringBuilder message = new StringBuilder(136);
			message.Append(Name).Append(" says, \"Nature offers many shapes. Choose my form: ");

			for (int formIndex = 0; formIndex < SupportedForms.Length; formIndex++)
			{
				if (formIndex > 0)
					message.Append(formIndex == SupportedForms.Length - 1 ? " or " : ", ");

				message.Append('[').Append(SupportedForms[formIndex].Name).Append(']');
			}

			message.Append(".\"");
			player.Out.SendMessage(message.ToString(), eChatType.CT_Say, eChatLoc.CL_PopupWindow);
		}

		public override bool Interact(GamePlayer player)
		{
			if (player == null || player != Owner)
				return false;

			SendFormSelectionPopup(player);
			return true;
		}

		public override bool WhisperReceive(GameLiving source, string text)
		{
			if (source is not GamePlayer player || player != Owner)
				return base.WhisperReceive(source, text);

			if (!TryGetFormByWhisper(text, out FormOption selectedForm))
				return base.WhisperReceive(source, text);

			SetPetForm(selectedForm);
			player.Out.SendMessage($"{Name} says, \"I now bear the {selectedForm.Name} form.\"", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
			ClearChat(player);
			return true;
		}
	}
}
