namespace DOL.GS
{
    /// <summary>
    /// Which table an icon id sent to the launcher is a row in.
    ///
    /// The client stacks three numbering schemes and they overlap almost completely, so a bare icon id says nothing
    /// on its own: 4275 is "Galaxy of Scintillation" read as a spell id and "Concentration" read as an icon id. The
    /// game client is told which to use — see the byte after the icon index in PacketLib1110.SendUpdateIcons, and
    /// the stock DOL line it derives from at PacketLib168.cs:2778 — and the launcher needs the same thing.
    ///
    ///   Icon  an icons.csv row id, which gives the sprite cell directly.
    ///   Spell a spells.csv row id, whose own Icon column gives the icons.csv row.
    ///   Style a styles.csv row id, resolved the same way as a spell.
    ///   Item  an item model id, resolved through the client's object table.
    /// </summary>
    public static class IconKind
    {
        public const string Icon = "icon";
        public const string Spell = "spell";
        public const string Style = "style";
        public const string Item = "item";

        /// <summary>
        /// Above this an ability's icon is a spell id rather than an icons.csv row. The client's own threshold; it
        /// works because icons.csv stops at 4578. A handful of abilities rely on it — Lookout carries 7351, which is
        /// a spells.csv row and not an icon row.
        /// </summary>
        public const int AbilityIconMax = 5000;

        /// <summary>How to read the icon on a live effect. Every effect is one of exactly two subclasses.</summary>
        public static string ForEffect(ECSGameEffect effect)
        {
            return effect is ECSGameAbilityEffect && effect.Icon <= AbilityIconMax ? Icon : Spell;
        }

        /// <summary>How to read <see cref="Ability.Icon"/>, which is usually an icons.csv row but not always.</summary>
        public static string ForAbility(int icon)
        {
            return icon <= AbilityIconMax ? Icon : Spell;
        }
    }
}
