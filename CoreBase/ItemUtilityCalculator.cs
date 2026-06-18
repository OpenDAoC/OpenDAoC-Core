namespace DOL
{
	public static class ItemUtilityCalculator
	{
		public static double GetSingleUtility(int bonusType, int bonus)
		{
			if (bonusType == 0 || bonus == 0)
				return 0;

			if (bonusType is >= 1 and <= 8 || bonusType == 156)
				return bonus * 0.6667;

			if (bonusType == 9)
				return bonus * 2.0;

			if (bonusType == 10)
				return bonus * 0.25;

			if (bonusType is >= 11 and <= 19)
				return bonus * 2.0;

			if (bonusType is >= 20 and <= 115)
				return bonus * 5.0;

			if (bonusType is 163 or 164 or 167 or 168 or 213)
				return bonus * 5.0;

			return 0;
		}
	}
}
