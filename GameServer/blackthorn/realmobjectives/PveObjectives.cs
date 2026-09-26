using System;
using System.Collections.Generic;
using DOL.Database;

namespace DOL.GS
{
    /// <summary>
    /// One mob an objective counts. A target is matched by name and by where it dies: in its zone
    /// when one is given, otherwise anywhere in its region, for the few that sit outside the zone
    /// they belong to.
    /// </summary>
    public readonly record struct PveTarget(string Name, ushort ZoneId, ushort RegionId = 0)
    {
        public bool Matches(GameNPC npc)
        {
            return ZoneId != 0
                ? npc.CurrentZone?.ID == ZoneId
                : npc.CurrentRegionID == RegionId;
        }
    }

    /// <summary>
    /// A PvE objective: a set of targets to kill, either by each account for itself (the clears,
    /// settled when the time runs out) or by the realm as a whole (the kills, won by the last one).
    /// </summary>
    public sealed class PveObjective : IRealmObjectiveDefinition
    {
        private readonly eRealm _realm;
        private readonly string[] _targetNames;

        public PveObjective(
            RealmObjectiveOption option,
            string name,
            string description,
            double valueFraction,
            ERealmObjectiveSettlement settlement,
            PveTarget[] targets,
            eRealm realm = eRealm.None,
            string participationMessage = null,
            byte downlevelLevel = 0,
            ushort dungeonRegionId = 0,
            string dungeonName = null)
        {
            if (targets.Length is 0 or > 63)
                throw new ArgumentException($"{name} must have between 1 and 63 targets.", nameof(targets));

            Option = option;
            Name = name;
            Description = description;
            ValueFraction = valueFraction;
            Settlement = settlement;
            Targets = targets;
            ParticipationMessage = participationMessage;
            DownlevelLevel = downlevelLevel;
            DungeonRegionId = dungeonRegionId;
            DungeonName = dungeonName;
            _realm = realm;
            _targetNames = new string[targets.Length];

            for (int index = 0; index < targets.Length; index++)
                _targetNames[index] = targets[index].Name;
        }

        public RealmObjectiveOption Option { get; }
        public ERealmObjectiveCategory Category => ERealmObjectiveCategory.PvE;
        public string Name { get; }
        public string Description { get; }
        public double ValueFraction { get; }
        public string ParticipationMessage { get; }
        public ERealmObjectiveSettlement Settlement { get; }
        public IReadOnlyList<string> TargetNames => _targetNames;
        public PveTarget[] Targets { get; }

        /// <summary>The level anyone above it is held at inside the dungeon once the grace period ends, or 0 for none.</summary>
        public byte DownlevelLevel { get; }

        /// <summary>The region the downlevel holds in. Each of these dungeons is a region of its own.</summary>
        public ushort DungeonRegionId { get; }

        /// <summary>The dungeon the downlevel holds in, for messages. Null when there is no downlevel.</summary>
        public string DungeonName { get; }

        /// <summary>Every PvE objective can always be started.</summary>
        public bool IsPossible(eRealm realm)
        {
            return true;
        }

        public bool IsAvailableTo(eRealm realm)
        {
            return _realm is eRealm.None || _realm == realm;
        }

        /// <summary>A clear asks the account to share in every kill; a realm kill asks it to share in one.</summary>
        public bool IsQualified(DBRealmObjectiveParticipant participant)
        {
            return Settlement is ERealmObjectiveSettlement.AtExpiry
                ? RealmObjectivePolicy.IsFullMask(participant.ProgressMask, Targets.Length)
                : participant.ContributorCharacterId != null;
        }
    }

    /// <summary>
    /// The PvE objectives of the <see cref="EStandingBonus.PveObjective"/> realm standing bonus.
    ///
    /// The rosters are written out here rather than read from Mob.IsNamed, so what is counted is
    /// plain to see whatever state a database is in, and so the nameds that only a script spawns
    /// are counted too. A name must match the mob exactly, save for case.
    /// </summary>
    public sealed class PveObjectiveCatalog : IRealmObjectiveCatalog
    {
        public const double EpicZoneValue = 0.50;
        public const double BossDungeonValue = 0.50;
        public const double RealmKillValue = 0.75;
        public const double BeliathanValue = 0.50;
        public const double RaidBossValue = 1.00;

        private const ushort DarknessFallsZone = 249;
        private const ushort SummonersHallZone = 248;

        private readonly IRealmObjectiveDefinition[] _definitions;
        private readonly Dictionary<RealmObjectiveOption, IRealmObjectiveDefinition> _byOption;
        private readonly Dictionary<string, List<(PveObjective objective, int index)>> _targetsByName = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>A low level dungeon: its realm, zone and region, the level it holds players at, and its nameds.</summary>
        private readonly record struct Dungeon(eRealm Realm, ushort ZoneId, ushort RegionId, string Name, byte Level, string[] Nameds);

        private static readonly Dungeon[] Dungeons =
        {
            new(eRealm.Hibernia, 221, 221, "Muire Tomb", 17, new[] { "Alsandair Muire", "Beare Muire", "Conaire Muire", "Frang", "Hellhag", "Kacey Muire", "Quillan Muire", "Scorpionida Regina", "Shyena Muire" }),
            new(eRealm.Hibernia, 223, 223, "Koalinth Caverns", 20, new[] { "Horned Cave Toad", "Koalinth Castellan", "Koalinth Elder", "Master of Ceremonies", "Pelagian Alliant" }),
            new(eRealm.Hibernia, 222, 222, "Spraggon Den", 23, new[] { "Dramacus", "Eraliwyr", "Ghost of Tabor", "Ick", "Ruckus", "Spriggit", "Tabor", "Yadda" }),
            new(eRealm.Hibernia, 224, 224, "Treibh Caillte", 36, new[] { "Ceracor", "Dreaded Ursine", "Driff Tinel", "Helminth", "Hursk the Alchemist", "King Vian", "Lair Overseer", "Pericolias the Dreaded", "Scurry", "Thorg", "Webweaver" }),
            new(eRealm.Hibernia, 220, 220, "Coruscating Mine", 39, new[] { "Allyn", "Atur", "Duga", "Frat", "Frit", "Lobigan", "Overman Regnal", "Overseer of the Silver Hand", "Scratch", "Underviewer Treeal", "Viewer Etol" }),

            new(eRealm.Albion, 21, 21, "Tomb of Mithra", 11, new[] { "Acolyte Nascita", "Anilius", "Erisus", "Favonius Facilis", "Virilis" }),
            new(eRealm.Albion, 22, 22, "Keltoi Fogou", 19, new[] { "Archdruid Cadwallen", "Beven", "Dai", "Fane", "Gwern", "Meurig" }),
            new(eRealm.Albion, 24, 24, "Tepok's Mine", 28, new[] { "Director Botok", "Emissary Sebian", "Morvel Glyne", "Overseer Tepok", "Sarel Sebian", "Savant", "Tuder Glyne", "Whisperer" }),
            new(eRealm.Albion, 23, 23, "Catacombs of Cardova", 29, new[] { "Amminus pilus", "Caesar", "Crotus princeps praetorii", "Decurion", "Forgotten Emperor", "Olivarius princeps praetorii", "Pilus'Fury", "Skull Eater", "Taras princeps praetorii" }),
            new(eRealm.Albion, 19, 20, "Stonehenge Barrows", 40, new[] { "Albino Grugner", "Celtic sepulchre Chieftain", "Decayed Barbarian Chieftain", "High Priestess Ywera", "King's Wight", "Lifeblighter", "Mikolas", "Shade of Ambrosius Aurelianus", "Shade of Uther Pendragon", "Templar Avenger", "Wizard Lichas" }),

            new(eRealm.Midgard, 129, 129, "Nisse's Lair", 15, new[] { "Callilepis Nocturna", "Executioner", "Hnaki", "Nioll", "Nisse", "Ripp", "Rygnol", "Skirr" }),
            new(eRealm.Midgard, 128, 128, "Cursed Tomb", 19, new[] { "Bevard", "Draugr Commander", "Dread Lichess", "Haggert", "Rotting corpse", "Tomb Priestess", "Troika", "Way Keeper" }),
            new(eRealm.Midgard, 126, 126, "Vendo Caverns", 24, new[] { "Grjotgard", "Vendo Savager", "Vendo Snake Charmer" }),
            new(eRealm.Midgard, 127, 127, "Varulvhamn", 37, new[] { "Faz", "High Lord Athulf", "High Lord Modolfr", "High Lord Tarnkappe", "Hresvelgr", "King Hresvelgr", "Lord Bete", "Lord Brumma", "Lord Gifttand", "Lord Grym", "Lord Huggtand", "Lord Ungar", "Lord Vild", "Manstrale", "Ridder", "Ritter", "Thelod" }),
            new(eRealm.Midgard, 125, 125, "Spindelhalla", 40, new[] { "Danin", "Fas", "Igo", "Ond", "Scavenger Argo", "Smarta", "Te'Bui", "Vixitr", "Yleg" })
        };

        // Declared after the dungeons it is built from: static fields initialise in the order they
        // are written.
        public static PveObjectiveCatalog Instance { get; } = new();

        private PveObjectiveCatalog()
        {
            List<IRealmObjectiveDefinition> definitions = new(40);

            AddDungeons(definitions);

            definitions.Add(Clear(ERealmObjectiveKind.ClearEpicZone, eRealm.Albion, "Llyn Barfog", 7, EpicZoneValue, "bosses",
                Zone(7, "Mouth", "Legendary Afanc", "King of the Barfog Hills", "Fester", "Wrath of Mordred", "Teazanodwc")));

            // Loken and Kelic stand in the Midgard frontier region rather than in the Raumarik zone
            // itself, so they are matched by region.
            definitions.Add(Clear(ERealmObjectiveKind.ClearEpicZone, eRealm.Midgard, "Raumarik", 108, EpicZoneValue, "bosses",
                Concat(Zone(108, "Raumarik Revenant", "Hugi", "Oona", "Wretch of Winter", "Medina"),
                    Region(240, "Loken", "Kelic"))));

            definitions.Add(Clear(ERealmObjectiveKind.ClearEpicZone, eRealm.Hibernia, "Cursed Forest", 208, EpicZoneValue, "bosses",
                Zone(208, "Juggernaut", "Mystical Steed", "Cailean", "Green Maw", "Uafas Capall", "Wyvernic Wraith", "Flame", "Orey-eyed Oghamist", "Skeaghshee", "Giant Caithor")));

            definitions.Add(Clear(ERealmObjectiveKind.ClearBossDungeon, eRealm.None, "Doden's Gruva", 246, BossDungeonValue, "nameds",
                Zone(246, "Aros the Spiritmaster", "Gudlaugr", "Hamar", "Jarl Ormarr", "Mistress of Runes", "Thane Dyggve")));

            // The three lieutenants are spawned by script during the encounter.
            definitions.Add(Clear(ERealmObjectiveKind.ClearBossDungeon, eRealm.None, "Hall of the Corrupt", 277, BossDungeonValue, "nameds",
                Zone(277, "Aidon the Archwizard", "Captain Atwell", "Captain Bardalph", "Captain Heathyr", "Lady Darra", "Lieutenant Elva", "Lieutenant Meade", "Lieutenant Saxe", "Lord Gildas", "Sergeant Darryn", "Sergeant Eddison", "Sergeant Reede")));

            definitions.Add(Clear(ERealmObjectiveKind.ClearBossDungeon, eRealm.None, "Marfach Caverns", 276, BossDungeonValue, "nameds",
                Zone(276, "Avartack the Champion", "Bas Altain", "Black Lady", "Blue Lady", "Chieftain Caimheul", "Dark Eldritch", "Red Lady", "Tinka")));

            definitions.Add(Kill(ERealmObjectiveKind.KillSummoners, 0, eRealm.None, "Slay the Summoners", "Summoner's Hall", RealmKillValue,
                Zone(SummonersHallZone, "Summoner Cunovinda", "Summoner Lossren", "Summoner Roesia", "Grand Summoner Govannon")));

            definitions.Add(Kill(ERealmObjectiveKind.KillHighLords, 0, eRealm.None, "Slay the High Lords", "Darkness Falls", RealmKillValue,
                Zone(DarknessFallsZone, "High Lord Baelerdoth", "High Lord Baln", "High Lord Oro", "High Lord Saeor")));

            definitions.Add(Kill(ERealmObjectiveKind.KillBeliathan, 0, eRealm.None, "Slay Beliathan", "Darkness Falls", BeliathanValue,
                Zone(DarknessFallsZone, "Beliathan")));

            definitions.Add(Kill(ERealmObjectiveKind.KillPrinces, 0, eRealm.None, "Slay the Princes", "Darkness Falls", RealmKillValue,
                Zone(DarknessFallsZone, "Prince Abdin", "Prince Asmoien", "Prince Ba'alorien", "Princess Nahemah")));

            definitions.Add(Kill(ERealmObjectiveKind.KillLegion, 0, eRealm.None, "Slay Legion", "Darkness Falls", RaidBossValue,
                Zone(DarknessFallsZone, "Legion")));

            definitions.Add(Kill(ERealmObjectiveKind.KillDragon, (int) eRealm.Albion, eRealm.Albion, "Slay Golestandt", "the Albion frontier", RaidBossValue,
                Region(239, "Golestandt")));

            definitions.Add(Kill(ERealmObjectiveKind.KillDragon, (int) eRealm.Midgard, eRealm.Midgard, "Slay Gjalpinulva", "the Midgard frontier", RaidBossValue,
                Region(240, "Gjalpinulva")));

            definitions.Add(Kill(ERealmObjectiveKind.KillDragon, (int) eRealm.Hibernia, eRealm.Hibernia, "Slay Cuuldurach the Glimmer King", "the Hibernia frontier", RaidBossValue,
                Region(241, "Cuuldurach the Glimmer King")));

            _definitions = definitions.ToArray();
            _byOption = new Dictionary<RealmObjectiveOption, IRealmObjectiveDefinition>(_definitions.Length);

            for (int index = 0; index < _definitions.Length; index++)
            {
                PveObjective objective = (PveObjective) _definitions[index];
                _byOption.Add(objective.Option, objective);

                for (int targetIndex = 0; targetIndex < objective.Targets.Length; targetIndex++)
                {
                    string targetName = objective.Targets[targetIndex].Name;

                    if (!_targetsByName.TryGetValue(targetName, out List<(PveObjective, int)> entries))
                    {
                        entries = new List<(PveObjective, int)>(1);
                        _targetsByName.Add(targetName, entries);
                    }

                    entries.Add((objective, targetIndex));
                }
            }
        }

        public ERealmObjectiveCategory Category => ERealmObjectiveCategory.PvE;

        public IReadOnlyList<IRealmObjectiveDefinition> Definitions => _definitions;

        public bool TryGetDefinition(RealmObjectiveOption option, out IRealmObjectiveDefinition definition)
        {
            return _byOption.TryGetValue(option, out definition);
        }

        /// <summary>Every objective target a mob of this name could be. Null for the great majority.</summary>
        public List<(PveObjective objective, int index)> GetTargets(string npcName)
        {
            return npcName != null && _targetsByName.TryGetValue(npcName, out List<(PveObjective, int)> entries) ? entries : null;
        }

        private static void AddDungeons(List<IRealmObjectiveDefinition> definitions)
        {
            int fewest = int.MaxValue;
            int most = 0;

            for (int index = 0; index < Dungeons.Length; index++)
            {
                fewest = Math.Min(fewest, Dungeons[index].Nameds.Length);
                most = Math.Max(most, Dungeons[index].Nameds.Length);
            }

            for (int index = 0; index < Dungeons.Length; index++)
            {
                Dungeon dungeon = Dungeons[index];
                PveTarget[] targets = Zone(dungeon.ZoneId, dungeon.Nameds);

                definitions.Add(new PveObjective(
                    option: new RealmObjectiveOption(ERealmObjectiveKind.ClearDungeon, dungeon.ZoneId),
                    name: $"Clear {dungeon.Name}",
                    description: $"Share in killing all {targets.Length} nameds of {dungeon.Name}: {string.Join(", ", dungeon.Nameds)}. "
                        + $"Everyone of your realm who has, across any of their characters, is rewarded when the objective ends. "
                        + $"Fifteen minutes after it begins, anyone of your realm in {dungeon.Name} above level {dungeon.Level} is downleveled to level {dungeon.Level} until they leave.",
                    valueFraction: RealmObjectivePolicy.GetDungeonValue(targets.Length, fewest, most),
                    settlement: ERealmObjectiveSettlement.AtExpiry,
                    targets: targets,
                    realm: dungeon.Realm,
                    downlevelLevel: dungeon.Level,
                    dungeonRegionId: dungeon.RegionId,
                    dungeonName: dungeon.Name));
            }
        }

        private static PveObjective Clear(ERealmObjectiveKind kind, eRealm realm, string place, ushort zoneId, double value, string noun, PveTarget[] targets)
        {
            return new PveObjective(
                option: new RealmObjectiveOption(kind, zoneId),
                name: $"Clear {place}",
                description: $"Share in killing all {targets.Length} {noun} of {place}: {JoinNames(targets)}. "
                    + "Everyone of your realm who has, across any of their characters, is rewarded when the objective ends.",
                valueFraction: value,
                settlement: ERealmObjectiveSettlement.AtExpiry,
                targets: targets,
                realm: realm);
        }

        private static PveObjective Kill(ERealmObjectiveKind kind, int targetId, eRealm realm, string name, string place, double value, PveTarget[] targets)
        {
            string names = JoinNames(targets);

            return new PveObjective(
                option: new RealmObjectiveOption(kind, targetId),
                name: name,
                description: targets.Length == 1
                    ? $"Your realm must slay {names} in {place}. Everyone of your realm who shares in the kill is rewarded."
                    : $"Your realm must slay {names} in {place}. Everyone of your realm who shares in any of those kills is rewarded when the last falls.",
                valueFraction: value,
                settlement: ERealmObjectiveSettlement.OnWin,
                targets: targets,
                realm: realm,
                participationMessage: targets.Length == 1
                    ? null
                    : $"You have played your part in {name}. You will be rewarded if your realm slays the rest before the objective expires.");
        }

        private static PveTarget[] Zone(ushort zoneId, params string[] names)
        {
            PveTarget[] targets = new PveTarget[names.Length];

            for (int index = 0; index < names.Length; index++)
                targets[index] = new PveTarget(names[index], zoneId);

            return targets;
        }

        private static PveTarget[] Region(ushort regionId, params string[] names)
        {
            PveTarget[] targets = new PveTarget[names.Length];

            for (int index = 0; index < names.Length; index++)
                targets[index] = new PveTarget(names[index], ZoneId: 0, RegionId: regionId);

            return targets;
        }

        private static PveTarget[] Concat(PveTarget[] first, PveTarget[] second)
        {
            PveTarget[] targets = new PveTarget[first.Length + second.Length];
            first.CopyTo(targets, 0);
            second.CopyTo(targets, first.Length);
            return targets;
        }

        private static string JoinNames(PveTarget[] targets)
        {
            string[] names = new string[targets.Length];

            for (int index = 0; index < targets.Length; index++)
                names[index] = targets[index].Name;

            return names.Length switch
            {
                1 => names[0],
                2 => $"{names[0]} and {names[1]}",
                _ => $"{string.Join(", ", names, 0, names.Length - 1)} and {names[^1]}"
            };
        }
    }

    /// <summary>The kill hook that moves PvE objectives along.</summary>
    public static class PveObjectives
    {
        private static readonly eRealm[] PlayerRealms = { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia };

        /// <summary>
        /// A mob died and <paramref name="players"/> were credited with the kill. Runs for every
        /// death, so it leaves at once while no realm runs a PvE objective, and otherwise costs a
        /// single name lookup for every mob that is no objective's target.
        /// </summary>
        public static void OnNpcKilled(GameNPC npc, ICollection<GamePlayer> players)
        {
            if (players.Count == 0 || !RealmObjectiveService.HasActive(ERealmObjectiveCategory.PvE))
                return;

            List<(PveObjective objective, int index)> entries = PveObjectiveCatalog.Instance.GetTargets(npc.Name);

            if (entries == null)
                return;

            for (int entryIndex = 0; entryIndex < entries.Count; entryIndex++)
            {
                (PveObjective objective, int targetIndex) = entries[entryIndex];

                if (!objective.Targets[targetIndex].Matches(npc))
                    continue;

                for (int realmIndex = 0; realmIndex < PlayerRealms.Length; realmIndex++)
                {
                    eRealm realm = PlayerRealms[realmIndex];

                    if (!RealmObjectiveService.TryGetActive(realm: realm, category: ERealmObjectiveCategory.PvE, active: out RealmObjectiveService.ActiveObjective active)
                        || active.Definition != objective)
                    {
                        continue;
                    }

                    List<GamePlayer> realmPlayers = null;

                    foreach (GamePlayer player in players)
                    {
                        if (player.Realm == realm)
                            (realmPlayers ??= new List<GamePlayer>(players.Count)).Add(player);
                    }

                    if (realmPlayers != null)
                        RealmObjectiveService.RecordTargetKill(active: active, targetIndex: targetIndex, targetName: npc.Name, players: realmPlayers);
                }
            }
        }
    }
}
