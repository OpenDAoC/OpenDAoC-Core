using DOL.Database;
using DOL.Language;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.ServerProperties;
using DOL.GS.Styles;
using DOL.Language;

namespace DOL.GS
{
    /// <summary>
    /// GamePlayer Utils Extension Class
    /// </summary>
    public static class GamePlayerUtils
    {
        private static readonly HashSet<eProperty> _bonusesToBeDisplayed =
        [
            eProperty.MaxMana,
            eProperty.MaxHealth,
            eProperty.HealthRegenerationAmount,
            eProperty.PowerRegenerationAmount,
            eProperty.SpellRange,
            eProperty.ArcheryRange,
            eProperty.MeleeSpeed,
            eProperty.MeleeDamage,
            eProperty.RangedDamage,
            eProperty.BladeturnReinforcement,
            eProperty.DefensiveBonus,
            eProperty.NegativeReduction,
            eProperty.PieceAblative,
            eProperty.ReactionaryStyleDamage,
            eProperty.SpellPowerCost,
            eProperty.StyleCostReduction,
            eProperty.ToHitBonus,
            eProperty.ArcherySpeed,
            eProperty.ArrowRecovery,
            eProperty.BuffEffectiveness,
            eProperty.CastingSpeed,
            eProperty.OffhandDamageAndChance,
            eProperty.DebuffEffectiveness,
            eProperty.Fatigue,
            eProperty.HealingEffectiveness,
            eProperty.PowerPool,
            eProperty.ResistPierce,
            eProperty.SpellDamage,
            eProperty.SpellDuration,
            eProperty.StyleDamage,
            eProperty.MaxHealthCapBonus,
            eProperty.BountyPoints,
            eProperty.XpPoints,
            eProperty.Conversion,
            eProperty.StyleAbsorb,
            eProperty.RealmPoints,
            eProperty.ArcaneSyphon
        ];

        #region Spot and Area Description / Translation
        /// <summary>
        /// Get Spot Description Checking Any Area with Description or Zone Description
        /// </summary>
        /// <param name="reg"></param>
        /// <param name="spot"></param>
        /// <returns></returns>
        public static string GetSpotDescription(this Region reg, IPoint3D spot)
        {
            return reg.GetSpotDescription(spot.X, spot.Y, spot.Z);
        }
        
        /// <summary>
        /// Get Spot Description Checking Any Area with Description or Zone Description
        /// </summary>
        /// <param name="reg"></param>
        /// <param name="x"></param>
        /// <param name="y"></param>
        /// <param name="z"></param>
        /// <returns></returns>
        public static string GetSpotDescription(this Region reg, int x, int y, int z)
        {
            if (reg != null)
            {
                var area = reg.GetAreasOfSpot(x, y, z).OfType<AbstractArea>().FirstOrDefault(a => a.DisplayMessage && !string.IsNullOrEmpty(a.Description));
                
                if (area != null)
                    return area.Description;
                
                var zone = reg.GetZone(x, y);
                
                if (zone != null)
                    return zone.Description;
                
                return reg.Description;
            }
            
            return string.Empty;
        }

        /// <summary>
        /// Get Spot Description Checking Any Area with Description or Zone Description and Try Translating it
        /// </summary>
        /// <param name="reg"></param>
        /// <param name="client"></param>
        /// <param name="spot"></param>
        /// <returns></returns>
        public static string GetTranslatedSpotDescription(this Region reg, GameClient client, IPoint3D spot)
        {
            return reg.GetTranslatedSpotDescription(client, spot.X, spot.Y, spot.Z);
        }
        
        /// <summary>
        /// Get Spot Description Checking Any Area with Description or Zone Description and Try Translating it
        /// </summary>
        /// <param name="reg"></param>
        /// <param name="client"></param>
        /// <param name="x"></param>
        /// <param name="y"></param>
        /// <param name="z"></param>
        /// <returns></returns>
        public static string GetTranslatedSpotDescription(this Region reg, GameClient client, int x, int y, int z)
        {
            if (reg != null)
            {
                var area = reg.GetAreasOfSpot(x, y, z).OfType<AbstractArea>().FirstOrDefault(a => a.DisplayMessage);
                
                // Try Translate Area First
                if (area != null)
                {
                    var lng = LanguageMgr.GetTranslation(client, area) as DbLanguageArea;
                    
                    if (lng != null && !string.IsNullOrEmpty(lng.ScreenDescription))
                        return lng.ScreenDescription;
                            
                    return area.Description;
                }

                string explorationAreaDescription = ExplorationAreaControllerNPC.GetAreaDescriptionAtSpot(reg, x, y, z);
                if (!string.IsNullOrEmpty(explorationAreaDescription))
                {
                    return explorationAreaDescription;
                }
                
                var zone = reg.GetZone(x, y);
                
                // Try Translate Zone
                if (zone != null)
                {
                    var lng = LanguageMgr.GetTranslation(client, zone) as DbLanguageZone;
                    if (lng != null)
                        return lng.ScreenDescription;
                    
                    return zone.Description;
                }
                
                return reg.Description;
            }
            
            return string.Empty;			
        }
        
        /// <summary>
        /// Get Player Spot Description Checking Any Area with Description or Zone Description and Try Translating it
        /// </summary>
        /// <param name="player"></param>
        /// <returns></returns>
        public static string GetTranslatedSpotDescription(this GamePlayer player)
        {
            return player.GetTranslatedSpotDescription(player.CurrentRegion, player.X, player.Y, player.Z);
        }
        
        /// <summary>
        /// Get Player Spot Description Checking Any Area with Description or Zone Description and Try Translating it
        /// </summary>
        /// <param name="player"></param>
        /// <param name="region"></param>
        /// <param name="x"></param>
        /// <param name="y"></param>
        /// <param name="z"></param>
        /// <returns></returns>
        public static string GetTranslatedSpotDescription(this GamePlayer player, Region region, int x, int y, int z)
        {
            return player.Client.GetTranslatedSpotDescription(region, x, y, z);
        }
        
        /// <summary>
        /// Get Client Spot Description Checking Any Area with Description or Zone Description and Try Translating it
        /// </summary>
        /// <param name="client"></param>
        /// <param name="region"></param>
        /// <param name="x"></param>
        /// <param name="y"></param>
        /// <param name="z"></param>
        /// <returns></returns>
        public static string GetTranslatedSpotDescription(this GameClient client, Region region, int x, int y, int z)
        {
            return region.GetTranslatedSpotDescription(client, x, y, z);
        }
        
        /// <summary>
        /// Get Player Spot Description Checking Any Area with Description or Zone Description 
        /// </summary>
        /// <param name="player"></param>
        /// <returns></returns>
        public static string GetSpotDescription(this GamePlayer player)
        {
            return player.GetTranslatedSpotDescription();
        }
        
        /// <summary>
        /// Get Player's Bind Spot Description Checking Any Area with Description or Zone Description 
        /// </summary>
        /// <param name="player"></param>
        /// <returns></returns>
        public static string GetBindSpotDescription(this GamePlayer player)
        {
            return player.GetTranslatedSpotDescription(WorldMgr.GetRegion((ushort)player.BindRegion), player.BindXpos, player.BindYpos, player.BindZpos);
        }
        #endregion
        
        #region player skills / bonuses
        /// <summary>
        /// Updates all disabled skills to player
        /// </summary>
        public static void UpdateDisabledSkills(this GamePlayer player, List<Ability> newAbilities = null)
        {
            // [BT] Rewritten
            // Collect all usable skills (excluding Specialization)
            List<Skill> skills = new List<Skill>();
            var allUsableSkills = player.GetAllUsableSkills();
            foreach (var skt in allUsableSkills)
            {
                if (!(skt.Item1 is Specialization))
                {
                    skills.Add(skt.Item1);
                }
            }

            // Collect all usable list spells
            var allUsableListSpells = player.GetAllUsableListSpells();
            foreach (var sl in allUsableListSpells)
            {
                foreach (var spell in sl.Item2)
                {
                    skills.Add(spell);
                }
            }

            List<(Skill, int)> result = new();
            foreach (var sk in skills)
            {
                if (sk is Ability ability && newAbilities != null && newAbilities.Contains(ability))
                {
                    // resets the duration to what is saved in the db, then adds the current game loop time to it.
                    player.UpdateDisabledSkillDuration(ability);
                }

                int duration = player.GetSkillDisabledDuration(sk);
                result.Add(new(sk, duration));
            }

            player.Out.SendDisableSkill(result);
        }

        /// <summary>
        /// Reset all disabled skills to player
        /// </summary>
        public static void ResetDisabledSkills(this GamePlayer player)
        {
            foreach (Skill skl in player.GetAllDisabledSkills())
            {
                player.RemoveDisabledSkill(skl);
            }
            
            player.UpdateDisabledSkills();
        }

        /// <summary>
        /// Delve Player Bonuses for Info Window
        /// </summary>
        /// <param name="player"></param>
        /// <returns></returns>
        public static ICollection<string> GetBonusesInfo(this GamePlayer player)
        {
            var info = new List<string>();

            /*
            <Begin Info: Bonuses (snapshot)>
            Resistances
             Crush: +25%/+0%
             Slash: +28%/+0%
             Thrust: +28%/+0%
             Heat: +25%/+0%
             Cold: +25%/+0%
             Matter: +26%/+0%
             Body: +31%/+0%
             Spirit: +21%/+0%
             Energy: +26%/+0%

            Special Item Bonuses
             +20% to Power Pool
             +3% to all Melee Damage
             +6% to all Stat Buff Spells
             +23% to all Heal Spells
             +3% to Melee Combat Speed
             +10% to Casting Speed

            Realm Rank Bonuses
             +7 to ALL Specs

            Relic Bonuses
             +20% to all Melee Damage

            Outpost Bonuses
             none

            <End Info>
             */

            info.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerBonusesListRequestHandler.HandlePacket.Resist"));

            eProperty[] resistProperties =
            [
                eProperty.Resist_Crush,
                eProperty.Resist_Slash,
                eProperty.Resist_Thrust,
                eProperty.Resist_Heat,
                eProperty.Resist_Cold,
                eProperty.Resist_Matter,
                eProperty.Resist_Body,
                eProperty.Resist_Spirit,
                eProperty.Resist_Energy,
                // eProperty.Resist_Natural
            ];

            foreach (eProperty prop in resistProperties)
            {
                int nonAbilityBonus = player.GetModifiedFromItems(prop) + player.GetModifiedFromBuffs(prop) + SkillBase.GetRaceResist(player.Race, (eResist) prop);
                int abilityBonus = player.AbilityBonus[prop];
                string name = SkillBase.GetPropertyName(prop);
                info.Add($" {name}: {nonAbilityBonus:+0;-0}%/{abilityBonus:+0;-0}%");
            }

            info.Add(" ");
            info.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerBonusesListRequestHandler.HandlePacket.Special"));

            foreach (eProperty property in Enum.GetValues<eProperty>())
            {
                if (player.ItemBonus[property] <= 0 || !_bonusesToBeDisplayed.Contains(property))
                    continue;

                if (property is eProperty.PowerPool)
                {
                    int powercap = Math.Min(player.ItemBonus[eProperty.PowerPoolCapBonus], 50);
                    int powerpool = player.ItemBonus[property];
                    info.Add(ItemBonusDescription(Math.Min(powerpool, powercap + 25), (int) property));
                }
                else if (property is eProperty.MaxMana)
                {
                    int maxMana = player.ItemBonus[property];
                    info.Add(ItemBonusDescription(Math.Min(maxMana, 26), (int) property));
                }
                else if (property is eProperty.MaxHealth)
                {
                    int hitscap = Math.Min(player.ItemBonus[eProperty.MaxHealthCapBonus], 200);
                    int hits = player.ItemBonus[property];
                    info.Add(ItemBonusDescription(Math.Min(hits, hitscap + 200), (int) property));
                }
                else
                    info.Add(ItemBonusDescription(player.ItemBonus[property], (int) property));
            }

            info.Add(" ");
            info.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerBonusesListRequestHandler.HandlePacket.Realm"));
            if (player.RealmLevel > 10)
                info.Add(string.Format(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerBonusesListRequestHandler.HandlePacket.Specs", player.RealmLevel / 10)));
            else
                info.Add(" none");
            info.Add(" ");
            info.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerBonusesListRequestHandler.HandlePacket.Relic"));

            RealmRelicState relicState = RelicMgr.GetRealmState(player.Realm);
            int meleeRelicBonus = (int) Math.Round((RelicBonusPolicy.GetMonsterDamageMultiplier(relicState, eRelicType.Strength) - 1.0) * 100);
            int magicRelicBonus = (int) Math.Round((RelicBonusPolicy.GetMonsterDamageMultiplier(relicState, eRelicType.Magic) - 1.0) * 100);
            int structureRelicBonus = (int) Math.Round((RelicBonusPolicy.GetStructureDamageMultiplier(relicState) - 1.0) * 100);
            int standingRelicBonus = (int) Math.Round((relicState.StandingFactor - 1.0) * 100);

            info.Add($" Weapon damage to monsters: {meleeRelicBonus}%");
            info.Add($" Spell damage to monsters: {magicRelicBonus}%");
            info.Add($" Damage to structures: {structureRelicBonus}%");
            info.Add($" Realm standing bonuses: {standingRelicBonus}%");

            // info.Add(" ");
            // info.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "PlayerBonusesListRequestHandler.HandlePacket.Outpost"));
            // info.Add("TODO, this needs to be written");

            return info;
        }
        
        /// <summary>
        /// Helper For Bonus Description
        /// </summary>
        /// <param name="iBonus"></param>
        /// <param name="iBonusType"></param>
        /// <returns></returns>
        private static string ItemBonusDescription(int iBonus, int iBonusType)
        {
            //This displays the bonuses just like the Live servers. there is a check against the pts/% differences
            string str = ((iBonusType == 9) | (iBonusType == 150) | (iBonusType == 210) | (iBonusType == 10) | (iBonusType == 151) | (iBonusType == 186)) ? "pts of " : "% to ";  //150(Health Regen) 151(PowerRegen) and 186(Style reductions) need the prefix of "pts of " to be correct

            //we need to only display the effective bonus, cut off caps

            //Lifeflight add

            //iBonusTypes that cap at 10
            //SpellRange, ArcheryRange, MeleeSpeed, MeleeDamage, RangedDamage, ArcherySpeed,
            //CastingSpeed, ResistPierce, SpellDamage, StyleDamage
            if (iBonusType == (int)eProperty.SpellRange || iBonusType == (int)eProperty.ArcheryRange || iBonusType == (int)eProperty.MeleeSpeed
                || iBonusType == (int)eProperty.MeleeDamage || iBonusType == (int)eProperty.RangedDamage || iBonusType == (int)eProperty.ArcherySpeed
                || iBonusType == (int)eProperty.CastingSpeed || iBonusType == (int)eProperty.ResistPierce || iBonusType == (int)eProperty.SpellDamage || iBonusType == (int)eProperty.StyleDamage)
            {
                if (iBonus > 10)
                    iBonus = 10;
            }

            //cap at 25 with no chance of going over
            //DebuffEffectivness, BuffEffectiveness, HealingEffectiveness
            //SpellDuration
            if (iBonusType == (int)eProperty.DebuffEffectiveness || iBonusType == (int)eProperty.BuffEffectiveness || iBonusType == (int)eProperty.HealingEffectiveness || iBonusType == (int)eProperty.SpellDuration || iBonusType == (int)eProperty.ArcaneSyphon)
            {
                if (iBonus > 25)
                    iBonus = 25;
            }
            //hitscap, caps at 200
            if (iBonusType == (int)eProperty.MaxHealthCapBonus)
            {
                if (iBonus > 200)
                    iBonus = 200;
            }
            //cap at 25, but can get overcaps
            //PowerPool
            //This will need to be done in the method that calls this method.
            //if (iBonusType == (int)eProperty.PowerPool)
            //{
            //    if (iBonus > 25)
            //        iBonus = 50;
            //}
            //caps at 50
            //PowerPoolCapBonus
            if (iBonusType == (int)eProperty.PowerPoolCapBonus)
            {
                if (iBonus > 50)
                    iBonus = 50;
            }

            return string.Format("+{0}{1}{2}", iBonus, str, SkillBase.GetPropertyName(((eProperty)iBonusType)));
        }
        #endregion

        public static List<(SpellLine, List<Skill>)> UpdateUsableListSpells(GamePlayer player, List<(SpellLine, List<Skill>)> usableListSpells)
        {
            // Map existing tuples by SpellLine ID so we can preserve SpellLine objects where appropriate.
            Dictionary<int, (SpellLine, List<Skill>)> existingMap = new(usableListSpells.Count);

            foreach (var item in usableListSpells)
            {
                // If duplicates exist (shouldn't happen), last one wins.
                if (item != default)
                    existingMap[item.Item1.ID] = item;
            }

            // Use two buckets to preserve the Base -> Spec order.
            List<(SpellLine, List<Skill>)> newBase = new();
            List<(SpellLine, List<Skill>)> newSpec = new();

            foreach (Specialization spec in player.GetSpecList())
            {
                if (spec.HybridSpellList)
                    continue;

                var spellsMap = spec.GetLinesSpellsForLiving(player);

                foreach (SpellLine sl in spec.GetSpellLinesForLiving(player))
                {
                    // Do not reuse the inner List<Skill>; callers may still be reading previous snapshots.
                    List<Skill> innerList = new();
                    SpellLine line = sl;

                    if (existingMap.TryGetValue(sl.ID, out var existingTuple))
                        line = existingTuple.Item1 == sl ? existingTuple.Item1 : sl;

                    // Populate the inner list with skills.
                    SpellLine key = spellsMap.Keys.FirstOrDefault(k => k.ID == sl.ID);

                    if (key != null && spellsMap.TryGetValue(key, out List<Skill> spellsInLine))
                        innerList.AddRange(spellsInLine);

                    (SpellLine, List<Skill>) tuple = new(line, innerList);

                    if (sl.IsBaseLine)
                        newBase.Add(tuple);
                    else
                        newSpec.Add(tuple);
                }
            }

            usableListSpells.Clear();
            usableListSpells.AddRange(newBase);
            usableListSpells.AddRange(newSpec);
            return usableListSpells;
        }

        public static List<(Skill, Skill)> UpdateUsableSkills(GamePlayer player, List<(Skill, Skill)> usableSkills)
        {
            int count = usableSkills.Count;

            // Map existing indices.
            // - Specs, Abilities, Styles: Map by unique ID.
            // - Spells: Map by SpellLine ID using a Queue to preserve slot order.

            Dictionary<SkillKey, int> idMap = new(count);
            Dictionary<int, Queue<int>> spellSlots = new();
            Dictionary<int, Queue<int>> songSlots = new();

            for (int i = 0; i < count; i++)
            {
                var item = usableSkills[i];
                Skill skill = item.Item1;
                Skill parent = item.Item2; // Usually the SpellLine or Spec.

                if (skill is Spell spell)
                {
                    if (parent is SpellLine spellLine)
                    {
                        var targetDict = spell.NeedInstrument ? songSlots : spellSlots;

                        if (!targetDict.TryGetValue(spellLine.ID, out Queue<int> queue))
                        {
                            queue = new();
                            targetDict[spellLine.ID] = queue;
                        }

                        queue.Enqueue(i);
                    }
                }
                else
                {
                    // Specs, Abilities, Styles -> Strict ID matching.
                    SkillKey key = SkillKey.GetKey(skill);

                    if (!idMap.ContainsKey(key))
                        idMap[key] = i;
                }
            }

            bool[] visited = ArrayPool<bool>.Shared.Rent(count);

            try
            {
                Array.Clear(visited, 0, count);

                List<(Skill, Skill)> newSpecs = new();
                List<(Skill, Skill)> newOthers = new();

                IList<Specialization> specs = player.GetSpecList();
                List<(Specialization spec, IDictionary<SpellLine, List<Skill>> spellLines)> hybridSpellLists = new(specs.Count);

                // Order matters.

                // Specs.
                foreach (Specialization spec in specs)
                {
                    if (spec.HybridSpellList)
                        hybridSpellLists.Add((spec, spec.GetLinesSpellsForLiving(player)));

                    if (!spec.Trainable)
                        continue;

                    if (idMap.TryGetValue(SkillKey.GetKey(spec), out int index))
                        UpdateAt(usableSkills, visited, index, spec, spec);
                    else
                        newSpecs.Add(new(spec, spec));
                }

                // Abilities.
                foreach (Specialization spec in specs)
                {
                    foreach (Ability ability in spec.GetAbilitiesForLiving(player))
                    {
                        // Retrieve the actual ability from the player to preserve any customizations.
                        Ability ab = player.GetAbility(ability.KeyName) ?? ability;

                        if (idMap.TryGetValue(SkillKey.GetKey(ab), out int index))
                            UpdateAt(usableSkills, visited, index, ab, spec);
                        else
                            newOthers.Add(new(ab, spec));
                    }
                }

                // Hybrid spells (no songs).
                foreach (var (spec, spellLines) in hybridSpellLists)
                {
                    foreach (var pair in spellLines)
                    {
                        // [BT] The hybrid archery spell lines ride along on real bow specs (Longbows/Composite
                        // Bow/Recurve Bow, via LiveSpellHybridSpecialization) since they're auto-granted by spec
                        // level rather than trained separately - while the kill switch is off they must stay
                        // fully out of the spell list, not just uncastable. Every other hybrid spec (Augmentation,
                        // Enhancement, Nurture, Soulrending, etc.) is untouched by this check. GMs/Admins bypass
                        // this, same as the casting-time and trainer-preview checks.
                        if (!Properties.ENABLE_HYBRID_ARCHERY && pair.Key.KeyName.StartsWith("HybridArchery_") &&
                            player.Client.Account.PrivLevel < (uint) ePrivLevel.GM)
                        {
                            continue;
                        }

                        spellSlots.TryGetValue(pair.Key.ID, out Queue<int> availableIndices);

                        foreach (Skill skill in pair.Value)
                        {
                            if (skill is Spell spell && !spell.NeedInstrument)
                            {
                                if (availableIndices != null && availableIndices.Count > 0)
                                {
                                    int index = availableIndices.Dequeue();
                                    UpdateAt(usableSkills, visited, index, spell, pair.Key);
                                }
                                else
                                    newOthers.Add(new(spell, pair.Key));
                            }
                        }
                    }
                }

                // Songs.
                foreach (var (spec, spellLines) in hybridSpellLists)
                {
                    foreach (var pair in spellLines)
                    {
                        songSlots.TryGetValue(pair.Key.ID, out Queue<int> availableIndices);

                        foreach (Skill skill in pair.Value)
                        {
                            if (skill is Spell spell && spell.NeedInstrument)
                            {
                                if (availableIndices != null && availableIndices.Count > 0)
                                {
                                    int index = availableIndices.Dequeue();
                                    UpdateAt(usableSkills, visited, index, spell, pair.Key);
                                }
                                else
                                    newOthers.Add(new(spell, pair.Key));
                            }
                        }
                    }
                }

                // Styles.
                foreach (Specialization spec in specs)
                {
                    foreach (Style style in spec.GetStylesForLiving(player))
                    {
                        if (idMap.TryGetValue(SkillKey.GetKey(style), out int index))
                            UpdateAt(usableSkills, visited, index, style, spec);
                        else
                            newOthers.Add(new(style, spec));
                    }
                }

                // Remove any skill that wasn't visited (upgraded or kept).
                int writeIndex = 0;
                int specBlockEnd = 0;

                for (int i = 0; i < count; i++)
                {
                    if (visited[i])
                    {
                        if (i != writeIndex)
                            usableSkills[writeIndex] = usableSkills[i];

                        if (usableSkills[writeIndex].Item1 is Specialization)
                            specBlockEnd++;

                        writeIndex++;
                    }
                }

                if (writeIndex < count)
                    usableSkills.RemoveRange(writeIndex, count - writeIndex);

                if (newSpecs.Count > 0)
                    usableSkills.InsertRange(specBlockEnd, newSpecs);

                if (newOthers.Count > 0)
                    usableSkills.AddRange(newOthers);

                return usableSkills;
            }
            finally
            {
                ArrayPool<bool>.Shared.Return(visited);
            }

            static void UpdateAt(List<(Skill, Skill)> list, bool[] visited, int index, Skill primary, Skill secondary)
            {
                visited[index] = true;
                var existing = list[index];

                if (existing.Item1 != primary || existing.Item2 != secondary)
                    list[index] = new(primary, secondary);
            }
        }

        private readonly record struct SkillKey(int Id, byte Type)
        {
            public static SkillKey GetKey(Skill skill)
            {
                if (skill is Specialization spec)
                    return new(spec.ID, 1);

                if (skill is Ability ability)
                    return new(ability.ID, 2);

                if (skill is Style style)
                    return new(style.ID, 4);

                return new(skill.ID, 0);
            }
        }
    }
}
