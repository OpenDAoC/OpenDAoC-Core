using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Styles;
using DOL.Language;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace DOL.GS
{
    public class PlayerStyleComponent : StyleComponent
    {
        private GamePlayer _playerOwner;
        private bool _awaitingBackupInput;

        public override bool CancelStyle
        {
            get => _playerOwner.DBCharacter != null && _playerOwner.DBCharacter.CancelStyle;
            set
            {
                if (_playerOwner.DBCharacter != null)
                    _playerOwner.DBCharacter.CancelStyle = value;
            }
        }

        public override bool AwaitingBackupInput
        {
            get => _awaitingBackupInput;
            set => _awaitingBackupInput = value;
        }
        
        // [BT] Thidranki and Old Frontiers bars keep their own automatic backup styles, per bolster
        // quickbar slot (BolsterQuickbarService), saved in the player settings row.
        private Dictionary<int, Dictionary<(eObjectType, eActiveWeaponSlot, bool), Style>> _bolsterBackupStyleMaps;
        private string _savedBolsterBackupStyles;

        public override Dictionary<(eObjectType, eActiveWeaponSlot, bool), Style> AutomaticBackupStyleMap
        {
            get
            {
                int slot = GetBolsterBackupStyleSlot();
                return slot == 0 ? _automaticBackupStylesMap : GetBolsterBackupStyleMap(slot);
            }
            set { }
        }

        private int GetBolsterBackupStyleSlot()
        {
            return _playerOwner is BTPlayer player ? BolsterQuickbarService.GetBackupStyleSlot(player) : 0;
        }

        private Dictionary<(eObjectType, eActiveWeaponSlot, bool), Style> GetBolsterBackupStyleMap(int slot)
        {
            LoadBolsterBackupStyleMaps();
            if (!_bolsterBackupStyleMaps.TryGetValue(slot, out var map))
                _bolsterBackupStyleMaps[slot] = map = new();
            return map;
        }

        private void LoadBolsterBackupStyleMaps()
        {
            if (_bolsterBackupStyleMaps != null)
                return;

            _bolsterBackupStyleMaps = new();
            string json = (_playerOwner as BTPlayer)?.Settings?.BolsterBackupStyles;
            _savedBolsterBackupStyles = json ?? string.Empty;
            if (string.IsNullOrEmpty(json))
                return;

            try
            {
                foreach (var pair in JsonSerializer.Deserialize<Dictionary<string, string>>(json))
                {
                    if (!int.TryParse(pair.Key, out int slot) || string.IsNullOrEmpty(pair.Value))
                        continue;
                    var map = new Dictionary<(eObjectType, eActiveWeaponSlot, bool), Style>();
                    PopulateAutomaticBackupStylesMap(pair.Value, map);
                    _bolsterBackupStyleMaps[slot] = map;
                }
            }
            catch (JsonException)
            {
            }
        }

        private void SaveBolsterBackupStyles()
        {
            if (_bolsterBackupStyleMaps == null || _playerOwner is not BTPlayer player || player.Settings == null)
                return;

            var slots = new SortedDictionary<string, string>();
            foreach (var pair in _bolsterBackupStyleMaps)
            {
                string json = GenerateAutomaticBackupStylesJSON(pair.Value);
                if (!string.IsNullOrEmpty(json))
                    slots[pair.Key.ToString()] = json;
            }

            string value = slots.Count == 0 ? string.Empty : JsonSerializer.Serialize(slots);
            if (value == _savedBolsterBackupStyles)
                return;

            _savedBolsterBackupStyles = value;
            player.Settings.BolsterBackupStyles = value;
            // Auto-properties don't mark the row dirty, and SaveObject skips clean rows.
            player.Settings.Dirty = true;
            GameServer.Database.SaveObject(player.Settings);
        }

        public PlayerStyleComponent(GamePlayer playerOwner) : base(playerOwner)
        {
            _playerOwner = playerOwner;
        }

        public void OnPlayerLoadFromDatabase()
        {
            DbCoreCharacter dbCharacter = _playerOwner.DBCharacter;

            if (dbCharacter == null)
                return;

            LoadAutomaticBackupStyles(dbCharacter.AutomaticBackupStyles);
        }

        public string SerializeAutomaticBackupStyles()
        {
            return GenerateAutomaticBackupStylesJSON();
        }

        public void LoadAutomaticBackupStyles(string json)
        {
            _automaticBackupStylesMap.Clear();

            if (string.IsNullOrEmpty(json))
                return;

            PopulateAutomaticBackupStylesMap(json);
        }

        public void OnPlayerSaveIntoDatabase()
        {
            DbCoreCharacter dbCharacter = _playerOwner.DBCharacter;

            if (dbCharacter == null)
                return;

            SaveBolsterBackupStyles();

            // The normal bars' map; the bolster ones are saved above.
            if (_automaticBackupStylesMap.Any() == false)
            {
                if (string.IsNullOrEmpty(dbCharacter.AutomaticBackupStyles) == false)
                    dbCharacter.AutomaticBackupStyles = "";

                return;
            }

            dbCharacter.AutomaticBackupStyles = GenerateAutomaticBackupStylesJSON();
        }

        public override Style GetStyleToUse()
        {
            if (NextCombatStyle == null)
                return null;

            // If the player no longer access to the style.
            bool keyFound = GetAutomaticBackupKey(out var styleKey, out var unused);
            Style applicableBackupStyle = null;
            if (keyFound)
                AutomaticBackupStyleMap.TryGetValue(styleKey, out applicableBackupStyle);
            // [BT] A style granted by a live Thidranki/Old Frontiers bolster is valid (BolsterSkills.CanUse).
            if (applicableBackupStyle != null && !BolsterSkills.CanUse(_playerOwner, applicableBackupStyle))
            {
                // The bolster bars' backups wait for the bolster while the client still holds those bars.
                if (GetBolsterBackupStyleSlot() == 0 || BolsterSkills.GetLiveGrantLevel(_playerOwner) > 0)
                {
                    _playerOwner.Out.SendMessage($"{applicableBackupStyle.Name} is no longer a valid backup style for your spec level and has been cleared.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    AutomaticBackupStyleMap.Remove(styleKey);
                }

                // Never fall back on it for this swing either.
                applicableBackupStyle = null;
            }

            AttackData lastAttackData = Owner.attackComponent.attackAction.LastAttackData;
            DbInventoryItem weapon = NextCombatStyle.WeaponTypeRequirement == (int) eObjectType.Shield ? Owner.ActiveLeftWeapon : Owner.ActiveWeapon;

            //determine which style will actually be used
            Style styleToUse;

            if (StyleProcessor.CanUseStyle(lastAttackData, Owner, NextCombatStyle, weapon))
                styleToUse = NextCombatStyle;
            else if (NextCombatBackupStyle != null)
                styleToUse = NextCombatBackupStyle;
            else if (applicableBackupStyle != null)
            {
                StyleProcessor.TryToUseStyle(Owner, applicableBackupStyle);
                styleToUse = NextCombatBackupStyle; // `NextCombatBackupStyle` became `AutomaticBackupStyle` if `TryToUse` succeeded.
            }
            else
                styleToUse = NextCombatStyle; // Not sure why.

            return styleToUse;
        }

        public override void DelveWeaponStyle(List<string> delveInfo, Style style)
        {
            StyleProcessor.DelveWeaponStyle(delveInfo, style, _playerOwner);
        }

        public override void AddStyle(Style style, bool notify)
        {
            lock (_stylesLock)
            {
                if (_styles.TryGetValue(style.ID, out Style existingStyle))
                {
                    existingStyle.Level = style.Level;
                    return;
                }

                _styles.Add(style.ID, style);
                _sortedStyles = null;

                if (!notify)
                    return;

                _playerOwner.Out.SendMessage(LanguageMgr.GetTranslation(_playerOwner.Client.Account.Language, "GamePlayer.RefreshSpec.YouLearn", style.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                string message = null;

                if (style.OpeningRequirementType is Style.eOpening.Offensive)
                {
                    switch (style.AttackResultRequirement)
                    {
                        case Style.eAttackResultRequirement.Style:
                        case Style.eAttackResultRequirement.Hit: // TODO: make own message for hit after styles DB is updated
                        {
                            Style reqStyle = SkillBase.GetStyleByID(style.OpeningRequirementValue, _playerOwner.CharacterClass.ID);

                            if (reqStyle == null)
                                message = LanguageMgr.GetTranslation(_playerOwner.Client.Account.Language, "GamePlayer.RefreshSpec.AfterStyle", "(style " + style.OpeningRequirementValue + " not found)");
                            else
                                message = LanguageMgr.GetTranslation(_playerOwner.Client.Account.Language, "GamePlayer.RefreshSpec.AfterStyle", reqStyle.Name);

                            break;
                        }
                        case Style.eAttackResultRequirement.Miss:
                        {
                            message = LanguageMgr.GetTranslation(_playerOwner.Client.Account.Language, "GamePlayer.RefreshSpec.AfterMissed");
                            break;
                        }
                        case Style.eAttackResultRequirement.Parry:
                        {
                            message = LanguageMgr.GetTranslation(_playerOwner.Client.Account.Language, "GamePlayer.RefreshSpec.AfterParried");
                            break;
                        }
                        case Style.eAttackResultRequirement.Block:
                        {
                            message = LanguageMgr.GetTranslation(_playerOwner.Client.Account.Language, "GamePlayer.RefreshSpec.AfterBlocked");
                            break;
                        }
                        case Style.eAttackResultRequirement.Evade:
                        {
                            message = LanguageMgr.GetTranslation(_playerOwner.Client.Account.Language, "GamePlayer.RefreshSpec.AfterEvaded");
                            break;
                        }
                        case Style.eAttackResultRequirement.Fumble:
                        {
                            message = LanguageMgr.GetTranslation(_playerOwner.Client.Account.Language, "GamePlayer.RefreshSpec.AfterFumbles");
                            break;
                        }
                    }
                }
                else if (style.OpeningRequirementType is Style.eOpening.Defensive)
                {
                    switch (style.AttackResultRequirement)
                    {
                        case Style.eAttackResultRequirement.Miss:
                        {
                            message = LanguageMgr.GetTranslation(_playerOwner.Client.Account.Language, "GamePlayer.RefreshSpec.TargetMisses");
                            break;
                        }
                        case Style.eAttackResultRequirement.Hit:
                        {
                            message = LanguageMgr.GetTranslation(_playerOwner.Client.Account.Language, "GamePlayer.RefreshSpec.TargetHits");
                            break;
                        }
                        case Style.eAttackResultRequirement.Parry:
                        {
                            message = LanguageMgr.GetTranslation(_playerOwner.Client.Account.Language, "GamePlayer.RefreshSpec.TargetParried");
                            break;
                        }
                        case Style.eAttackResultRequirement.Block:
                        {
                            message = LanguageMgr.GetTranslation(_playerOwner.Client.Account.Language, "GamePlayer.RefreshSpec.TargetBlocked");
                            break;
                        }
                        case Style.eAttackResultRequirement.Evade:
                        {
                            message = LanguageMgr.GetTranslation(_playerOwner.Client.Account.Language, "GamePlayer.RefreshSpec.TargetEvaded");
                            break;
                        }
                        case Style.eAttackResultRequirement.Fumble:
                        {
                            message = LanguageMgr.GetTranslation(_playerOwner.Client.Account.Language, "GamePlayer.RefreshSpec.TargetFumbles");
                            break;
                        }
                        case Style.eAttackResultRequirement.Style:
                        {
                            message = LanguageMgr.GetTranslation(_playerOwner.Client.Account.Language, "GamePlayer.RefreshSpec.TargetStyle");
                            break;
                        }
                    }
                }

                if (!string.IsNullOrEmpty(message))
                    _playerOwner.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
    }
}
