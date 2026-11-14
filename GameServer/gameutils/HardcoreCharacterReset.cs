using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.Database;
using DOL.Events;
using DOL.GS.Housing;
using DOL.GS.PacketHandler.Client.v168;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// A Hardcore death does not delete or seal the character: it is rebuilt as a brand new level 1 character.
    ///
    /// The reset goes through the same steps as <see cref="CharacterCreateRequestHandler"/>: a fresh
    /// <see cref="DbCoreCharacter"/> row (new ObjectId, every column at its creation default) is added and
    /// <see cref="DatabaseEvent.CharacterCreated"/> is fired, so start location, starting equipment, base
    /// class, starting crafting skill and the character creation server properties are applied exactly as
    /// for a new character. Everything stored against the old character id (inventory, quests, effects,
    /// tasks, macros, kill counts, ...) is left behind with it, the same as a normal character delete, and
    /// a <see cref="DbCoreCharacterBackup"/> is written first.
    ///
    /// Kept from the old character: name, account slot, realm, race, gender, class as created, appearance,
    /// creation stat allocation and character modes (Hardcore stays on, so the run starts again).
    /// Also kept, because they are not character progress: guild membership, friends/ignore lists and an
    /// owned house (re-keyed to the new character id).
    /// </summary>
    public static class HardcoreCharacterReset
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private static readonly eStat[] CreationStats =
        [
            eStat.STR, eStat.DEX, eStat.CON, eStat.QUI, eStat.INT, eStat.PIE, eStat.EMP, eStat.CHR
        ];

        /// <summary>
        /// Resets every character on the client's account whose Hardcore run ended in death.
        /// Characters that are currently in the world are skipped. Returns true when anything was reset.
        /// </summary>
        public static bool ResetPending(GameClient client)
        {
            DbCoreCharacter[] characters = client?.Account?.Characters;

            if (characters == null || characters.Length == 0)
                return false;

            bool anyReset = false;

            foreach (DbCoreCharacter character in characters)
            {
                if (character == null || !character.NeedsHardcoreReset())
                    continue;

                if (client.Player != null && client.Player.ObjectState is GameObject.eObjectState.Active && client.Player.InternalID == character.ObjectId)
                    continue;

                anyReset |= Reset(client, character) != null;
            }

            return anyReset;
        }

        /// <summary>
        /// Rebuilds <paramref name="oldCharacter"/> as a new level 1 character and returns the new row, or null on failure.
        /// The old character must not be in the world.
        /// </summary>
        public static DbCoreCharacter Reset(GameClient client, DbCoreCharacter oldCharacter)
        {
            if (client?.Account == null || oldCharacter == null)
                return null;

            string oldId = oldCharacter.ObjectId;
            int oldLevel = oldCharacter.Level;

            try
            {
                DbCoreCharacter newCharacter = BuildCreationCharacter(oldCharacter);

                // Keep a backup exactly like a normal character delete, so staff can still restore the old run.
                DbCoreCharacterBackup backupCharacter = new(oldCharacter);

                foreach (DbCoreCharacterBackupXCustomParam customParam in backupCharacter.CustomParams)
                    GameServer.Database.AddObject(customParam);

                GameServer.Database.AddObject(backupCharacter);

                IList<DBMacro> macros = GameServer.Database.SelectObjects<DBMacro>(DB.Column("PlayerID").IsEqualTo(oldId));

                if (macros?.Count > 0)
                    GameServer.Database.DeleteObject(macros);

                // The name must be free before the new row is added.
                GameServer.Database.DeleteObject(oldCharacter);
                GameServer.Database.AddObject(newCharacter);

                // Same hook the character creation handler fires: start location, starting gear, base class, ...
                GameEventMgr.Notify(DatabaseEvent.CharacterCreated, null, new CharacterEventArgs(newCharacter, client));

                // Social ties are not progress; keep them.
                if (!string.IsNullOrEmpty(oldCharacter.GuildID) && GuildMgr.GetGuildByGuildID(oldCharacter.GuildID) != null)
                {
                    newCharacter.GuildID = oldCharacter.GuildID;
                    newCharacter.GuildRank = oldCharacter.GuildRank;
                }

                newCharacter.SerializedFriendsList = oldCharacter.SerializedFriendsList;
                newCharacter.SerializedIgnoreList = oldCharacter.SerializedIgnoreList;

                GameServer.Database.SaveObject(newCharacter);

                MoveHouse(oldId, newCharacter.ObjectId);

                client.Account.Characters = null;
                GameServer.Database.FillObjectRelations(client.Account);

                if (log.IsInfoEnabled)
                    log.Info($"[CHARACTER MODE] Hardcore reset: {newCharacter.Name} (account {client.Account.Name}) level {oldLevel} -> {newCharacter.Level}, character id {oldId} -> {newCharacter.ObjectId}.");

                AuditMgr.AddAuditEntry(client, AuditType.Character, AuditSubtype.CharacterCreate, $"hardcore reset from level {oldLevel} ({oldId})", newCharacter.Name);
                return newCharacter;
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error($"[CHARACTER MODE] Hardcore reset failed for {oldCharacter.Name} ({oldId}) on account {client.Account.Name}", e);

                return null;
            }
        }

        /// <summary>
        /// The row <see cref="CharacterCreateRequestHandler"/> would build for this character's creation choices.
        /// </summary>
        public static DbCoreCharacter BuildCreationCharacter(DbCoreCharacter old)
        {
            DbCoreCharacter ch = new()
            {
                AccountName = old.AccountName,
                Name = old.Name,
                AccountSlot = old.AccountSlot,
                Level = 1,
                Realm = old.Realm,
                // StartAsBaseClass turns this back into the base class on the creation event when that rule is on.
                Class = old.Class,
                Gender = old.Gender,
                Race = old.Race,
                CreationModel = old.CreationModel,
                CurrentModel = old.CreationModel,
                // Client 1126+ sends no start region; the start location handler picks the classic town.
                Region = 0,
                EyeSize = old.EyeSize,
                LipSize = old.LipSize,
                EyeColor = old.EyeColor,
                HairColor = old.HairColor,
                FaceType = old.FaceType,
                HairStyle = old.HairStyle,
                MoodType = old.MoodType,
                CustomisationStep = old.CustomisationStep,
                CreationDate = DateTime.Now,
                Endurance = 100,
                MaxEndurance = 100,
                Concentration = 100,
                MaxSpeed = GamePlayer.PLAYER_BASE_SPEED,
                // The Hardcore run starts again.
                HCFlag = old.HCFlag,
                CharacterModes = old.CharacterModes,
                DeathCount = 0
            };

            Dictionary<eStat, int> stats = GetCreationStats(old);
            ch.Strength = stats[eStat.STR];
            ch.Dexterity = stats[eStat.DEX];
            ch.Constitution = stats[eStat.CON];
            ch.Quickness = stats[eStat.QUI];
            ch.Intelligence = stats[eStat.INT];
            ch.Piety = stats[eStat.PIE];
            ch.Empathy = stats[eStat.EMP];
            ch.Charisma = stats[eStat.CHR];
            ch.StoreBaseStats(
                stats[eStat.STR],
                stats[eStat.DEX],
                stats[eStat.CON],
                stats[eStat.QUI],
                stats[eStat.INT],
                stats[eStat.PIE],
                stats[eStat.EMP],
                stats[eStat.CHR]);

            return ch;
        }

        /// <summary>
        /// The stats the character was created with: the stored creation stats, or, for older characters
        /// without them, the current stats minus the level growth.
        /// </summary>
        private static Dictionary<eStat, int> GetCreationStats(DbCoreCharacter old)
        {
            Dictionary<eStat, int> stored = null;

            if (old.HasStoredBaseStats)
            {
                stored = new()
                {
                    [eStat.STR] = old.BaseStrength,
                    [eStat.DEX] = old.BaseDexterity,
                    [eStat.CON] = old.BaseConstitution,
                    [eStat.QUI] = old.BaseQuickness,
                    [eStat.INT] = old.BaseIntelligence,
                    [eStat.PIE] = old.BasePiety,
                    [eStat.EMP] = old.BaseEmpathy,
                    [eStat.CHR] = old.BaseCharisma
                };

                if (IsValidCreation(old, stored))
                    return stored;
            }

            Dictionary<eStat, int> current = new()
            {
                [eStat.STR] = old.Strength,
                [eStat.DEX] = old.Dexterity,
                [eStat.CON] = old.Constitution,
                [eStat.QUI] = old.Quickness,
                [eStat.INT] = old.Intelligence,
                [eStat.PIE] = old.Piety,
                [eStat.EMP] = old.Empathy,
                [eStat.CHR] = old.Charisma
            };

            ICharacterClass characterClass = ScriptMgr.FindCharacterClass(old.Class);

            if (characterClass != null)
            {
                Dictionary<eStat, int> derived = new();

                foreach (eStat stat in CreationStats)
                {
                    derived[stat] = current[stat] - CharacterStatValidator.GetLevelGrowth(
                        stat,
                        characterClass.PrimaryStat,
                        characterClass.SecondaryStat,
                        characterClass.TertiaryStat,
                        old.Level);
                }

                if (IsValidCreation(old, derived))
                    return derived;
            }

            if (log.IsWarnEnabled)
                log.Warn($"[CHARACTER MODE] Hardcore reset could not rebuild a valid creation stat allocation for {old.Name} ({old.ObjectId}); using the stored values.");

            return stored ?? current;
        }

        private static bool IsValidCreation(DbCoreCharacter old, Dictionary<eStat, int> stats)
        {
            return CharacterStatValidator.Validate(old, stats, out int distributedPoints, onlyValidateBaseStats: true)
                && distributedPoints == CharacterStatValidator.PointDistributionBudget;
        }

        private static void MoveHouse(string oldId, string newId)
        {
            House house = HouseMgr.GetHouseByCharacterIds([oldId]);

            if (house == null)
                return;

            HouseMgr.ReKeyHouseStorage(oldId, newId, true);
            house.OwnerID = newId;
            house.SaveIntoDatabase();
        }
    }
}
