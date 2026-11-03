namespace DOL.GS.RealmAbilities
{
    public static class AtlasRAHelpers
    {
        public static bool HasBlackthornPrerequirements(GamePlayer player, int level, eStat stat)
        {
            if (level <= 5) return true;
            
            switch (stat)
            {
                case eStat.STR:
                    if (level > 7 && GetAugStrLevel(player) >= 3) return true;
                    if (level <= 7 && GetAugStrLevel(player) >= 2) return true;
                    return false;
                case eStat.DEX:
                    if (level > 7 && GetAugDexLevel(player) >= 3) return true;
                    if (level <= 7 && GetAugDexLevel(player) >= 2) return true;
                    return false;
                case eStat.CON:
                    if (level > 7 && GetAugConLevel(player) >= 3) return true;
                    if (level <= 7 && GetAugConLevel(player) >= 2) return true;
                    return false;
                case eStat.QUI:
                    if (level > 7 && GetAugQuiLevel(player) >= 3) return true;
                    if (level <= 7 && GetAugQuiLevel(player) >= 2) return true;
                    return false;
                case eStat.ACU:
                    if (level > 7 && GetAugAcuityLevel(player) >= 3) return true;
                    if (level <= 7 && GetAugAcuityLevel(player) >= 2) return true;
                    return false;
            }
            return false;
        }
        
        /// <summary>
        /// 6 stat points per level (Augmented Str, Dex, etc).
        /// </summary>
        public static int GetStatEnhancerAmountForLevel(int level)
        {
            if (level < 1) return 0;

            switch (level)
            {
                case 1: return 6;
                case 2: return 12;
                case 3: return 18;
                case 4: return 24;
                case 5: return 30;
                default: return 30;
            }
        }
        
        public static int GetNNFStatEnhancerAmountForLevel(int level)
        {
            if (level < 1) return 0;

            switch (level)
            {
                case 1: return 6;
                case 2: return 12;
                case 3: return 18;
                case 4: return 23;
                case 5: return 28;
                case 6: return 32;
                case 7: return 36;
                case 8: return 40;
                case 9: return 44;
                default: return 0;
            }
        }

        /// <summary>
        /// 3% per level.
        /// </summary>
        public static int GetPropertyEnhancer3AmountForLevel(int level)
        {
            if (level < 1) return 0;

            switch (level)
            {
                case 1: return 3;
                case 2: return 6;
                case 3: return 9;
                case 4: return 12;
                case 5: return 15;
                default: return 15;
            }
        }

        /// <summary>
        /// 5% per level.
        /// </summary>
        public static int GetPropertyEnhancer5AmountForLevel(int level)
        {
            if (level < 1) return 0;

            switch (level)
            {
                case 1: return 5;
                case 2: return 10;
                case 3: return 15;
                case 4: return 20;
                case 5: return 25;
                default: return 25;
            }
        }
        
        public static int BlackthornMasteryHelperHighScaling(int level)
        {
            if (level < 1) return 0;

            switch (level)
            {
                case 1: return 4;
                case 2: return 8;
                case 3: return 12;
                case 4: return 15;
                case 5: return 18;
                case 6: return 21;
                case 7: return 24;
                case 8: return 27;
                case 9: return 30;
                default: return 0;
            }
        }
        
        public static int BlackthornMasteryHelperMediumScaling(int level)
        {
            if (level < 1) return 0;

            switch (level)
            {
                case 1: return 3;
                case 2: return 6;
                case 3: return 9;
                case 4: return 12;
                case 5: return 15;
                case 6: return 18;
                case 7: return 21;
                case 8: return 23;
                case 9: return 25;
                default: return 0;
            }
        }
        
        public static int BlackthornMasteryHelperLowScaling(int level)
        {
            if (level < 1) return 0;

            switch (level)
            {
                case 1: return 2;
                case 2: return 4;
                case 3: return 6;
                case 4: return 8;
                case 5: return 10;
                case 6: return 12;
                case 7: return 14;
                case 8: return 16;
                case 9: return 18;
                default: return 0;
            }
        }


        public static int GetNNFUpgradeCostFor9LevelRA(int currentLevel)
        {
            switch (currentLevel)
            {
                case 0: return 1;
                case 1: return 1;
                case 2: return 2;
                case 3: return 3;
                case 4: return 3;
                case 5: return 5;
                case 6: return 5;
                case 7: return 7;
                case 8: return 7;
                default: return 1000;
            }
        }

        
        /// <summary>
        /// Shared by almost all passive OF Realm Abilities.
        /// </summary>
        public static int GetCommonUpgradeCostFor5LevelsRA(int currentLevel)
        {
            switch (currentLevel)
            {
                case 0: return 1;
                case 1: return 3;
                case 2: return 6;
                case 3: return 10;
                case 4: return 14;
                default: return 1000;
            }
        }

        /// <summary>
        /// Shared by almost all active OF Realm Abilities (that have more than one level).
        /// </summary>
        public static int GetCommonUpgradeCostFor3LevelsRA(int currentLevel)
        {
            switch (currentLevel)
            {
                case 0: return 3;
                case 1: return 6;
                case 2: return 10;
                default: return 1000;
            }
        }

        public static int GetAugDexLevel(GameLiving living)
        {
            AtlasOF_RADexterityEnhancer augDex = living.GetAbility<AtlasOF_RADexterityEnhancer>();
            if (augDex == null)
                return 0;

            return living.CalculateSkillLevel(augDex);
        }

        public static int GetAugStrLevel(GameLiving living)
        {
            AtlasOF_RAStrengthEnhancer augStr = living.GetAbility<AtlasOF_RAStrengthEnhancer>();
            if (augStr == null)
                return 0;

            return living.CalculateSkillLevel(augStr);
        }

        public static int GetAugConLevel(GameLiving living)
        {
            AtlasOF_RAConstitutionEnhancer augCon = living.GetAbility<AtlasOF_RAConstitutionEnhancer>();
            if (augCon == null)
                return 0;

            return living.CalculateSkillLevel(augCon);
        }

        public static int GetAugAcuityLevel(GameLiving living)
        {
            AtlasOF_RAAcuityEnhancer augAcuity = living.GetAbility<AtlasOF_RAAcuityEnhancer>();

            if (augAcuity == null)
                return 0;

            return living.CalculateSkillLevel(augAcuity);
        }

        public static int GetAugQuiLevel(GameLiving living)
        {
            AtlasOF_RAQuicknessEnhancer augQui = living.GetAbility<AtlasOF_RAQuicknessEnhancer>();

            if (augQui == null)
                return 0;

            return living.CalculateSkillLevel(augQui);
        }

        public static int GetSerenityLevel(GameLiving living)
        {
            AtlasOF_SerenityAbility raSerenity = living.GetAbility<AtlasOF_SerenityAbility>();

            if (raSerenity == null)
                return 0;

            return living.CalculateSkillLevel(raSerenity);
        }

        public static int GetFirstAidLevel(GameLiving player)
        {
            AtlasOF_FirstAid raFirstAid = player.GetAbility<AtlasOF_FirstAid>();

            if (raFirstAid == null)
                return 0;

            return player.CalculateSkillLevel(raFirstAid);
        }

        public static int GetLongshotLevel(GameLiving living)
        {
            AtlasOF_Longshot raLongshot = living.GetAbility<AtlasOF_Longshot>();

            if (raLongshot == null)
                return 0;

            return living.CalculateSkillLevel(raLongshot);
        }
    }
}
