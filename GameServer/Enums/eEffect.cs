namespace DOL.GS
{
    public enum eEffect
    {
        #region Positive Effects
        //positive effects
        Bladeturn,
        DamageAdd,
        DamageReturn,
        FocusShield,
        AblativeArmor,
        MeleeDamageBuff,
        MeleeHasteBuff,
        Celerity,
        MovementSpeedBuff,
        HealOverTime,
        CombatHeal,

        //stats
        StrengthBuff,
        DexterityBuff,
        ConstitutionBuff,
        QuicknessBuff,
        StrConBuff,
        DexQuiBuff,
        AcuityBuff,
        BaseAFBuff,
        SpecAFBuff,
        PaladinAf,
        PhysicalAbsorptionBuff,
        EvadeBuff,
        SavageStyleEvadeBuff,
        ParryBuff,
        SavageStyleParryBuff,

        //resists
        BodyResistBuff,
        SpiritResistBuff,
        EnergyResistBuff,
        HeatResistBuff,
        ColdResistBuff,
        MatterResistBuff,
        SlashResistBuff,
        CrushResistBuff,
        ThrustResistBuff,
        BodySpiritEnergyBuff,
        HeatColdMatterBuff,
        AllMagicResistsBuff,
        AllMeleeResistsBuff,
        AllResistsBuff,

        //regen
        HealthRegenBuff,
        EnduranceRegenBuff,
        PowerRegenBuff,

        //crafting
        ExtraCraftPoints,
        
        //rested
        Rested,

        // [BT] Custom relic buffs
        ThidrankirelicXPBuff,

        #endregion

        #region Negative Effects
        //persistent negative effects
        DamageOverTime,
        Bleed,
        Charm,
        Confusion,
        MovementSpeedDebuff,
        MeleeDamageDebuff,
        MeleeHasteDebuff,
        Disease,

        //Crowd Control Effects
        Stun,
        StunImmunity,
        Mez,
        MezImmunity,
        Snare,
        SnareImmunity,
        Nearsight,
        NearsightImmunity,

        //stat debuffs
        StrengthDebuff,
        DexterityDebuff,
        ConstitutionDebuff,
        QuicknessDebuff,
        StrConDebuff,
        WsConDebuff,
        DexQuiDebuff,
        AcuityDebuff,
        ArmorFactorDebuff,
        ArmorAbsorptionDebuff,

        //resist debuffs
        BodyResistDebuff,
        SpiritResistDebuff,
        EnergyResistDebuff,
        HeatResistDebuff,
        ColdResistDebuff,
        MatterResistDebuff,
        SlashResistDebuff,
        CrushResistDebuff,
        ThrustResistDebuff,
        NaturalResistDebuff,
        AllMeleeResistsDebuff,
        #endregion

        //other
        Unknown,
        DirectDamage,
        Pulse,
        FacilitatePainworking,
        MesmerizeDurationBuff,
        FatigueConsumptionBuff,
        FatigueConsumptionDebuff,
        Pet,
        OffensiveProc,
        DefensiveProc,
        HereticPiercingMagic,
        PiercingMagic,
        ResurrectionIllness,
        RvrResurrectionIllness,
        Stealth,
        Sprint,
        Berserk,
        Engage,
        Guard,
        Intercept,
        Protect,
        QuickCast,
        RapidFire,
        SureShot,
        TrueShot,
        Stag,
        TripleWield,
        Camouflage,
        Shade,
        DirtyTricks,
        DirtyTricksDetrimental,
        ArcheryReduction,
        Charge,
        NPCStunImmunity,
        NPCMezImmunity,
        // Realm Abilities
        BunkerOfFaith,
        AmelioratingMelodies,
        SoldiersBarricade,
        ReflexAttack,
        WhirlingDervish,
        Viper,
        MajesticWill,
        TrueSight,
        ShadowRun,
        ShadowRunCCImmunity,
        Vanish,
        BatteryOfLife,
        RuneOfDecimation,
        MasteryOfConcentration,
        Juggernaut,
        ForestheartAmbusher,
        Volley,
        StrikingTheSoul,
        SpeedOfSound,
        Ichor,
        BGBolster,
        DownLevel,
        SeveringTheTether,
        SputinsLegacy,
        SputinsLegacyRezz,
        DashingDefense,
        BlissfulIgnorance,
        LoadTest,
        LoadTestHeal,
        BattleYellTaunt,
        StealthPrevention,
        StealthLore,
        StealthCrowdPenalty,
        StealthExposed,
        SupplyLines,


        HeatColdMatterDebuff,
        BodyEnergySpiritDebuff
    }
}
