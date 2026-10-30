using System;
using System.Linq;
using DOL.Database;
using DOL.GS.Commands;

namespace DOL.GS.Bots
{
    public enum BotRole
    {
        Tank,
        Healer,
        Caster,
        Melee,
        /// <summary>Shoots from range with a bow; draws a melee weapon when something reaches it.</summary>
        Archer
    }

    public enum BotStance
    {
        /// <summary>Follow the owner, assist and heal.</summary>
        Follow,
        /// <summary>Hold position, still fight and heal.</summary>
        Stay,
        /// <summary>Follow, never start a fight.</summary>
        Passive
    }

    /// <summary>
    /// A companion bot: a real <see cref="BTPlayer"/> on a <see cref="FakeClient"/>, so combat,
    /// specs, spells, groups and Time Trials treat it exactly like a player. It is driven by a
    /// <see cref="BotBrain"/> ticked from <see cref="BotService"/> instead of client packets.
    /// </summary>
    public class BotPlayer : FakePlayer
    {
        public BotPlayer(GameClient client, DbCoreCharacter dbChar, DBBotProfile profile, GamePlayer owner) : base(client, dbChar)
        {
            Profile = profile;
            Owner = owner;
            Role = Enum.TryParse(profile.Role, true, out BotRole role) ? role : BotRoles.DefaultRole((eCharacterClass) profile.ClassId);
            Brain = new BotBrain(this);
        }

        public DBBotProfile Profile { get; }
        public GamePlayer Owner { get; internal set; }
        public BotRole Role { get; set; }
        public BotStance Stance { get; set; } = BotStance.Follow;
        public BotBrain Brain { get; }

        /// <summary>
        /// A real client reports whether its target is in view; bots have none, so spells and attacks would
        /// always fail the view check. Line of sight is already skipped for fake players.
        /// </summary>
        public override bool TargetInView
        {
            get => true;
            set { }
        }

        public override bool GroundTargetInView
        {
            get => true;
            set { }
        }

        /// <summary>
        /// Bots read the capped "fully templated" stat table instant-50 characters use (stats, health,
        /// resists, skills), since generated gear only covers armour, necklace and cloak with random bonuses.
        /// </summary>
        public override bool UsesMaxStats => true;

        /// <summary>A region change waits for the client to ask to be added again; bots have no client.</summary>
        internal bool PendingWorldAdd { get; set; }

        /// <summary>Set once the bot has been put in its owner's group after first entering the world.</summary>
        internal bool JoinedOwner { get; set; }

        public override bool MoveTo(ushort regionID, int x, int y, int z, ushort heading)
        {
            ushort oldRegion = CurrentRegionID;
            if (!base.MoveTo(regionID, x, y, z, heading))
                return false;

            if (regionID != oldRegion)
                PendingWorldAdd = true;
            Brain.OnTeleported();
            return true;
        }

        public override void Die(GameObject killer)
        {
            base.Die(killer);
            Brain.OnDied();
        }

        /// <summary>
        /// The base stats a real character of this level has: bots are created at the level directly, so the
        /// level-up code that adds them never runs. 30 creation points (+10 to each of the class's three
        /// stats), then from level 6 +1 primary every level, +1 secondary every 2nd, +1 tertiary every 3rd.
        /// </summary>
        private void ApplyCharacterStatGrowth()
        {
            eStat[] stats = { CharacterClass.PrimaryStat, CharacterClass.SecondaryStat, CharacterClass.TertiaryStat };
            foreach (eStat stat in stats)
            {
                if (stat != eStat.UNDEFINED)
                    ChangeBaseStat(stat, 10);
            }

            for (int i = 6; i <= Level; i++)
            {
                if (stats[0] != eStat.UNDEFINED)
                    ChangeBaseStat(stats[0], 1);
                if (stats[1] != eStat.UNDEFINED && (i - 6) % 2 == 0)
                    ChangeBaseStat(stats[1], 1);
                if (stats[2] != eStat.UNDEFINED && (i - 6) % 3 == 0)
                    ChangeBaseStat(stats[2], 1);
            }
        }

        /// <summary>
        /// The weapon generator puts two-handers, polearms and flex weapons (one per damage type) in the
        /// backpack instead of equipping them. Fill each empty weapon slot with the best one this class
        /// can use, so e.g. armsmen actually have a two-hander to switch to.
        /// </summary>
        private void EquipBestWeapons()
        {
            eInventorySlot[] weaponSlots =
            {
                eInventorySlot.TwoHandWeapon, eInventorySlot.RightHandWeapon,
                eInventorySlot.LeftHandWeapon, eInventorySlot.DistanceWeapon
            };

            foreach (eInventorySlot slot in weaponSlots)
            {
                if (Inventory.GetItem(slot) != null)
                    continue;

                // Prefer what the class can use, but don't leave the slot empty over it: the use check also
                // rejects slow weapons (speed 6.2+) as "broken", which catches some generated two-handers.
                DbInventoryItem best = Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                    .Where(item => item.Item_Type == (int) slot)
                    .OrderByDescending(item => HasAbilityToUseItem(item.Template))
                    .ThenByDescending(item => item.DPS_AF)
                    .ThenByDescending(item => item.Level)
                    .FirstOrDefault();
                // Placed directly, as the generator does: the player inventory's move refuses weapons its use
                // check calls "broken" (speed 6.2+), which includes many generated two-handers.
                if (best != null && Inventory.RemoveItem(best))
                    Inventory.AddItem(slot, best);
            }
        }

        /// <summary>Gives the bot the owner's level and a fresh set of gear and specs.</summary>
        internal void BuildBody(byte level)
        {
            Level = level;
            ChangeClass((eCharacterClass) Profile.ClassId);

            // ChangeClass maxes every line at 50; keep bots to what a player of this level could have.
            foreach (Specialization spec in GetSpecList())
            {
                if (spec != null)
                    spec.Level = Math.Min((int) Level, 50);
            }

            ApplyCharacterStatGrowth();
            RefreshSpecDependantSkills(false);

            // The player inventory refuses every move while dead ("You can't change your inventory when
            // dead!"), and a fresh body has no health yet; give it some before equipping.
            Health = MaxHealth;
            EquipBestWeapons();

            if (Inventory.GetItem(eInventorySlot.RightHandWeapon) != null)
                SwitchWeapon(eActiveWeaponSlot.Standard);
            else if (Inventory.GetItem(eInventorySlot.TwoHandWeapon) != null)
                SwitchWeapon(eActiveWeaponSlot.TwoHanded);

            Health = MaxHealth;
            Mana = MaxMana;
            Endurance = MaxEndurance;
        }
    }

    public static class BotRoles
    {
        public static BotRole DefaultRole(eCharacterClass characterClass)
        {
            switch (characterClass)
            {
                case eCharacterClass.Armsman:
                case eCharacterClass.Paladin:
                case eCharacterClass.Warrior:
                case eCharacterClass.Hero:
                    return BotRole.Tank;

                case eCharacterClass.Cleric:
                case eCharacterClass.Friar:
                case eCharacterClass.Healer:
                case eCharacterClass.Shaman:
                case eCharacterClass.Druid:
                case eCharacterClass.Bard:
                    return BotRole.Healer;

                case eCharacterClass.Wizard:
                case eCharacterClass.Theurgist:
                case eCharacterClass.Cabalist:
                case eCharacterClass.Sorcerer:
                case eCharacterClass.Necromancer:
                case eCharacterClass.Runemaster:
                case eCharacterClass.Spiritmaster:
                case eCharacterClass.Bonedancer:
                case eCharacterClass.Eldritch:
                case eCharacterClass.Enchanter:
                case eCharacterClass.Mentalist:
                case eCharacterClass.Animist:
                    return BotRole.Caster;

                case eCharacterClass.Scout:
                case eCharacterClass.Hunter:
                case eCharacterClass.Ranger:
                    return BotRole.Archer;

                default:
                    return BotRole.Melee;
            }
        }

        /// <summary>The realm a class belongs to, or None for base/unknown classes.</summary>
        public static eRealm RealmOf(eCharacterClass characterClass)
        {
            ICharacterClass info = ScriptMgr.FindCharacterClass((int) characterClass);
            if (info == null || info.EligibleRaces == null || info.EligibleRaces.Count == 0)
                return eRealm.None;
            return info.EligibleRaces.First().Realm;
        }

        /// <summary>Advanced classes a bot can be, for one realm.</summary>
        public static eCharacterClass[] Playable(eRealm realm)
        {
            return Enum.GetValues<eCharacterClass>()
                .Where(c => !Excluded.Contains(c) && RealmOf(c) == realm)
                .OrderBy(c => c.ToString())
                .ToArray();
        }

        private static readonly eCharacterClass[] Excluded =
        {
            eCharacterClass.Unknown,
            eCharacterClass.Vampiir, eCharacterClass.Warlock, eCharacterClass.Heretic, eCharacterClass.Valkyrie,
            eCharacterClass.MaulerAlb, eCharacterClass.MaulerMid, eCharacterClass.MaulerHib, eCharacterClass.Bainshee,
            eCharacterClass.Mage, eCharacterClass.Disciple, eCharacterClass.Viking, eCharacterClass.Magician,
            eCharacterClass.Guardian, eCharacterClass.Forester, eCharacterClass.Mystic, eCharacterClass.Stalker,
            eCharacterClass.Elementalist, eCharacterClass.Fighter, eCharacterClass.AlbionRogue, eCharacterClass.Acolyte,
            eCharacterClass.MidgardRogue, eCharacterClass.Naturalist, eCharacterClass.Seer,
        };
    }
}
