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
                case 1: return 4;
                case 2: return 8;
                case 3: return 12;
                case 4: return 17;
                case 5: return 22;
                case 6: return 28;
                case 7: return 34;
                case 8: return 41;
                case 9: return 48;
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
                case 1: return 3;
                case 2: return 6;
                case 3: return 9;
                case 4: return 12;
                case 5: return 15;
                case 6: return 19;
                case 7: return 23;
                case 8: return 27;
                case 9: return 31;
                default: return 0;
            }
        }
        
        public static int BlackthornMasteryHelperMediumScaling(int level)
        {
            if (level < 1) return 0;

            switch (level)
            {
                case 1: return 2;
                case 2: return 4;
                case 3: return 6;
                case 4: return 9;
                case 5: return 12;
                case 6: return 15;
                case 7: return 18;
                case 8: return 21;
                case 9: return 25;
                default: return 0;
            }
        }
        
        public static int BlackthornMasteryHelperLowScaling(int level)
        {
            if (level < 1) return 0;

            switch (level)
            {
                case 1: return 1;
                case 2: return 2;
                case 3: return 4;
                case 4: return 6;
                case 5: return 8;
                case 6: return 10;
                case 7: return 12;
                case 8: return 15;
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

        public static int GetAugDexLevel(GamePlayer player)
        {
            AtlasOF_RADexterityEnhancer augDex = player.GetAbility<AtlasOF_RADexterityEnhancer>();
            if (augDex == null)
                return 0;

            return player.CalculateSkillLevel(augDex);
        }

        public static int GetAugStrLevel(GamePlayer player)
        {
            AtlasOF_RAStrengthEnhancer augStr = player.GetAbility<AtlasOF_RAStrengthEnhancer>();
            if (augStr == null)
                return 0;

            return player.CalculateSkillLevel(augStr);
        }

        public static int GetAugConLevel(GamePlayer player)
        {
            AtlasOF_RAConstitutionEnhancer augCon = player.GetAbility<AtlasOF_RAConstitutionEnhancer>();
            if (augCon == null)
                return 0;

            return player.CalculateSkillLevel(augCon);
        }

        public static int GetAugAcuityLevel(GamePlayer player)
        {
            AtlasOF_RAAcuityEnhancer augAcuity = player.GetAbility<AtlasOF_RAAcuityEnhancer>();

            if (augAcuity == null)
                return 0;

            return player.CalculateSkillLevel(augAcuity);
        }

        public static int GetAugQuiLevel(GamePlayer player)
        {
            AtlasOF_RAQuicknessEnhancer augQui = player.GetAbility<AtlasOF_RAQuicknessEnhancer>();

            if (augQui == null)
                return 0;

            return player.CalculateSkillLevel(augQui);
        }

        public static int GetSerenityLevel(GamePlayer player)
        {
            AtlasOF_SerenityAbility raSerenity = player.GetAbility<AtlasOF_SerenityAbility>();

            if (raSerenity == null)
                return 0;

            return player.CalculateSkillLevel(raSerenity);
        }

        public static int GetFirstAidLevel(GamePlayer player)
        {
            AtlasOF_FirstAid raFirstAid = player.GetAbility<AtlasOF_FirstAid>();

            if (raFirstAid == null)
                return 0;

            return player.CalculateSkillLevel(raFirstAid);
        }

        public static int GetLongshotLevel(GamePlayer player)
        {
            AtlasOF_Longshot raLongshot = player.GetAbility<AtlasOF_Longshot>();

            if (raLongshot == null)
                return 0;

            return player.CalculateSkillLevel(raLongshot);
        }
    }
}
