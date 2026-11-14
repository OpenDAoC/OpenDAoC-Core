using System;

namespace DOL.Database
{
    [Flags]
    public enum CharacterMode
    {
        None = 0,
        Hardcore = 1,
        Permadeath = 2,
        Nightmare = 4,
        I50 = 8,
        RaceTo50 = 16
    }

    public static class CharacterModeExtensions
    {
        public static bool HasCharacterMode(this DbCoreCharacter character, CharacterMode mode)
        {
            if (character == null)
                return false;

            return (((CharacterMode)character.CharacterModes) & mode) == mode;
        }

        public static bool IsPermanentDeathLocked(this DbCoreCharacter character)
        {
            if (character == null || character.DeathCount == 0)
                return false;

            bool hardcoreActive = character.HCFlag || character.HasCharacterMode(CharacterMode.Hardcore);
            bool permadeathActive = character.HasCharacterMode(CharacterMode.Permadeath);
            return permadeathActive || (hardcoreActive && !character.HCCompleted);
        }

        /// <summary>
        /// A Hardcore run (without Permadeath) that ended in death: the character is reset to a new level 1
        /// character instead of staying sealed. It stays locked until the reset has run.
        /// </summary>
        public static bool NeedsHardcoreReset(this DbCoreCharacter character)
        {
            if (character == null || character.DeathCount == 0 || character.HCCompleted)
                return false;

            bool hardcoreActive = character.HCFlag || character.HasCharacterMode(CharacterMode.Hardcore);
            return hardcoreActive && !character.HasCharacterMode(CharacterMode.Permadeath);
        }

        /// <summary>The ghost model is presentation only; preserve the saved player model.</summary>
        public static ushort GetCharacterSelectionModel(this DbCoreCharacter character)
        {
            const ushort spiritModel = 395;
            return character.IsPermanentDeathLocked() ? spiritModel : (ushort)character.CurrentModel;
        }

        public static string GetPermanentDeathLockLocation(this DbCoreCharacter character)
        {
            if (!character.IsPermanentDeathLocked())
                return string.Empty;

            bool hardcoreActive = character.HCFlag || character.HasCharacterMode(CharacterMode.Hardcore);
            return hardcoreActive && !character.HCCompleted ? "Died in Hardcore" : "Died in Permadeath";
        }

    }
}
