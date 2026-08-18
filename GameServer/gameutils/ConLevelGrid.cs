using System.Collections.Generic;

namespace DOL.GS
{
    public static class ConLevelUtility
    {
        public const int MAX_LEVEL = 127 + 1; // Adding one to be able to use level 0 and so that indexes match entities' levels.

        public static short[,] BuildGrid(List<(short ConLevel, short Span)[]> data)
        {
            short[,] grid = new short[MAX_LEVEL, MAX_LEVEL];

            // Add missing data. For higher levels, we'll be using the data from level 50, shifted by one for every level difference.
            var lastKnownData = data[^1];

            for (int i = data.Count, j = 1; i < MAX_LEVEL; i++, j++)
            {
                data.Add(
                [
                    (-3, (short) (lastKnownData[0].Span + j)),
                    (-2, lastKnownData[1].Span),
                    (-1, lastKnownData[2].Span),
                    ( 0, lastKnownData[3].Span),
                    ( 1, lastKnownData[4].Span),
                    ( 2, lastKnownData[5].Span)
                ]);
            }

            for (int i = 0; i < data.Count; i++)
            {
                int index = 0;

                foreach (var (ConLevel, Span) in data[i])
                {
                    for (int j = 0; j < Span && index < MAX_LEVEL; j++, index++)
                        grid[i, index] = ConLevel;
                }

                // Fill remaining capacity with purple.
                for (; index < MAX_LEVEL; index++)
                    grid[i, index] = 3;
            }

            return grid;
        }

        public static int GetConLevel(short[,] grid, int userLevel, int targetLevel)
        {
            if (userLevel < 0 || userLevel >= grid.GetLength(0))
                return 0;

            if (targetLevel < 0 || targetLevel >= grid.GetLength(1))
                return (int)ConColor.Purple;

            return grid[userLevel, targetLevel];
        }

        public static ConColor GetConColor(int conLevel)
        {
            return (ConColor) conLevel is < ConColor.Grey or > ConColor.Purple ?
                ConColor.Unknown :
                (ConColor) conLevel;
        }
    }

    public static class CharacterConLevelGrid
    {
        private static readonly short[,] _conLevels;

        static CharacterConLevelGrid()
        {
            // One dictionary per level. Key value pairs represent a con level and a span (how many NPC levels from 0).
            // This will be used to populate `_conLevels`.
            // Data is from http://capnbry.net/daoc/concolors.html.
            List<(short, short)[]> data =
            [
                /* 0*/ [(0, 1), (1, 1), (2, 1)], // When forcing player level to 0, a level 0 NPC is grey, everything else is purple.
                /* 1*/ [(-1, 1), (0, 1), (1, 1), (2, 1)],
                /* 2*/ [(-2, 1), (-1, 1), (0, 1), (1, 1), (2, 1)],
                /* 3*/ [(-3, 1), (-2, 1), (-1, 1), (0, 1), (1, 1), (2, 1)],
                /* 4*/ [(-3, 2), (-2, 1), (-1, 1), (0, 1), (1, 1), (2, 1)],
                /* 5*/ [(-3, 3), (-2, 1), (-1, 1), (0, 1), (1, 1), (2, 1)],
                /* 6*/ [(-3, 4), (-2, 1), (-1, 1), (0, 1), (1, 1), (2, 1)],
                /* 7*/ [(-3, 5), (-2, 1), (-1, 1), (0, 1), (1, 1), (2, 1)],
                /* 8*/ [(-3, 6), (-2, 1), (-1, 1), (0, 1), (1, 1), (2, 1)],
                /* 9*/ [(-3, 7), (-2, 1), (-1, 1), (0, 1), (1, 1), (2, 1)],
                /*10*/ [(-3, 7), (-2, 1), (-1, 2), (0, 1), (1, 1), (2, 2)],
                /*11*/ [(-3, 7), (-2, 1), (-1, 2), (0, 2), (1, 2), (2, 2)],
                /*12*/ [(-3, 7), (-2, 2), (-1, 2), (0, 2), (1, 2), (2, 2)],
                /*13*/ [(-3, 8), (-2, 2), (-1, 2), (0, 2), (1, 2), (2, 2)],
                /*14*/ [(-3, 9), (-2, 2), (-1, 2), (0, 2), (1, 2), (2, 2)],
                /*15*/ [(-3, 10), (-2, 2), (-1, 2), (0, 2), (1, 2), (2, 2)],
                /*16*/ [(-3, 11), (-2, 2), (-1, 2), (0, 2), (1, 2), (2, 2)],
                /*17*/ [(-3, 12), (-2, 2), (-1, 2), (0, 2), (1, 2), (2, 2)],
                /*18*/ [(-3, 13), (-2, 2), (-1, 2), (0, 2), (1, 2), (2, 2)],
                /*19*/ [(-3, 14), (-2, 2), (-1, 2), (0, 2), (1, 2), (2, 2)],
                /*20*/ [(-3, 14), (-2, 2), (-1, 3), (0, 2), (1, 2), (2, 3)],
                /*21*/ [(-3, 14), (-2, 2), (-1, 3), (0, 3), (1, 3), (2, 3)],
                /*22*/ [(-3, 14), (-2, 3), (-1, 3), (0, 3), (1, 3), (2, 3)],
                /*23*/ [(-3, 15), (-2, 3), (-1, 3), (0, 3), (1, 3), (2, 3)],
                /*24*/ [(-3, 16), (-2, 3), (-1, 3), (0, 3), (1, 3), (2, 3)],
                /*25*/ [(-3, 17), (-2, 3), (-1, 3), (0, 3), (1, 3), (2, 3)],
                /*26*/ [(-3, 18), (-2, 3), (-1, 3), (0, 3), (1, 3), (2, 3)],
                /*27*/ [(-3, 19), (-2, 3), (-1, 3), (0, 3), (1, 3), (2, 3)],
                /*28*/ [(-3, 20), (-2, 3), (-1, 3), (0, 3), (1, 3), (2, 3)],
                /*29*/ [(-3, 21), (-2, 3), (-1, 3), (0, 3), (1, 3), (2, 3)],
                /*30*/ [(-3, 22), (-2, 3), (-1, 3), (0, 3), (1, 3), (2, 3)],
                /*31*/ [(-3, 23), (-2, 3), (-1, 3), (0, 3), (1, 3), (2, 3)],
                /*32*/ [(-3, 24), (-2, 3), (-1, 3), (0, 3), (1, 3), (2, 3)],
                /*33*/ [(-3, 25), (-2, 3), (-1, 3), (0, 3), (1, 3), (2, 3)],
                /*34*/ [(-3, 26), (-2, 3), (-1, 3), (0, 3), (1, 3), (2, 3)],
                /*35*/ [(-3, 26), (-2, 3), (-1, 3), (0, 4), (1, 4), (2, 3)],
                /*36*/ [(-3, 26), (-2, 3), (-1, 3), (0, 5), (1, 5), (2, 4)],
                /*37*/ [(-3, 26), (-2, 4), (-1, 3), (0, 5), (1, 5), (2, 5)],
                /*38*/ [(-3, 26), (-2, 4), (-1, 4), (0, 5), (1, 5), (2, 5)],
                /*39*/ [(-3, 26), (-2, 4), (-1, 5), (0, 5), (1, 5), (2, 5)],
                /*40*/ [(-3, 26), (-2, 5), (-1, 5), (0, 5), (1, 5), (2, 5)],
                /*41*/ [(-3, 27), (-2, 5), (-1, 5), (0, 5), (1, 5), (2, 5)],
                /*42*/ [(-3, 28), (-2, 5), (-1, 5), (0, 5), (1, 5), (2, 5)],
                /*43*/ [(-3, 29), (-2, 5), (-1, 5), (0, 5), (1, 5), (2, 5)],
                /*44*/ [(-3, 30), (-2, 5), (-1, 5), (0, 5), (1, 5), (2, 5)],
                /*45*/ [(-3, 31), (-2, 5), (-1, 5), (0, 5), (1, 5), (2, 5)],
                /*46*/ [(-3, 32), (-2, 5), (-1, 5), (0, 5), (1, 5), (2, 5)],
                /*47*/ [(-3, 33), (-2, 5), (-1, 5), (0, 5), (1, 5), (2, 5)],
                /*48*/ [(-3, 34), (-2, 5), (-1, 5), (0, 5), (1, 5), (2, 5)],
                /*49*/ [(-3, 35), (-2, 5), (-1, 5), (0, 5), (1, 5), (2, 5)],
                /*50*/ [(-3, 36), (-2, 5), (-1, 5), (0, 5), (1, 5), (2, 5)]
                // From here data is missing.
            ];

            _conLevels = ConLevelUtility.BuildGrid(data);
        }

        public static int GetConLevel(int userLevel, int targetLevel)
        {
            return ConLevelUtility.GetConLevel(_conLevels, userLevel, targetLevel);
        }

        public static ConColor GetConColor(int conLevel)
        {
            return ConLevelUtility.GetConColor(conLevel);
        }

        // [BT]
        public static int GetLevelFromCharacterConLevel(int userLevel, int conLevel)
        {
            for (int i = 0; i < ConLevelUtility.MAX_LEVEL; i++)
            {
                if (_conLevels[userLevel, i] == conLevel)
                    return i;
            }

            return 0;
        }
    }

    public static class ItemConLevelGrid
    {
        private static readonly short[,] _conLevels;

        static ItemConLevelGrid()
        {
            // One dictionary per level. Key value pairs represent a con level and a span (how many item levels from 0).
            // This will be used to populate `_conLevels`.
            List<(short, short)[]> data =
            [
                /* 0*/ [(0, 2), (1, 1), (2, 1)],
                /* 1*/ [(0, 3), (1, 2), (2, 2)],
                /* 2*/ [(-1, 1), (0, 3), (1, 2), (2, 2)],
                /* 3*/ [(-1, 2), (0, 3), (1, 2), (2, 2)],
                /* 4*/ [(-2, 1), (-1, 2), (0, 3), (1, 2), (2, 2)],
                /* 5*/ [(-2, 2), (-1, 2), (0, 3), (1, 2), (2, 2)],
                /* 6*/ [(-3, 1), (-2, 2), (-1, 2), (0, 3), (1, 2), (2, 2)],
                /* 7*/ [(-3, 2), (-2, 2), (-1, 2), (0, 3), (1, 2), (2, 2)],
                /* 8*/ [(-3, 3), (-2, 2), (-1, 2), (0, 3), (1, 2), (2, 2)],
                /* 9*/ [(-3, 4), (-2, 2), (-1, 2), (0, 3), (1, 2), (2, 2)],
                /*10*/ [(-3, 4), (-2, 2), (-1, 3), (0, 3), (1, 2), (2, 3)],
                /*11*/ [(-3, 4), (-2, 2), (-1, 3), (0, 4), (1, 3), (2, 3)],
                /*12*/ [(-3, 4), (-2, 3), (-1, 3), (0, 4), (1, 3), (2, 3)],
                /*13*/ [(-3, 5), (-2, 3), (-1, 3), (0, 4), (1, 3), (2, 3)],
                /*14*/ [(-3, 6), (-2, 3), (-1, 3), (0, 4), (1, 3), (2, 3)],
                /*15*/ [(-3, 7), (-2, 3), (-1, 3), (0, 4), (1, 3), (2, 3)],
                /*16*/ [(-3, 8), (-2, 3), (-1, 3), (0, 4), (1, 3), (2, 3)],
                /*17*/ [(-3, 9), (-2, 3), (-1, 3), (0, 4), (1, 3), (2, 3)],
                /*18*/ [(-3, 10), (-2, 3), (-1, 3), (0, 4), (1, 3), (2, 3)],
                /*19*/ [(-3, 11), (-2, 3), (-1, 3), (0, 4), (1, 3), (2, 3)],
                /*20*/ [(-3, 11), (-2, 3), (-1, 4), (0, 4), (1, 3), (2, 4)],
                /*21*/ [(-3, 11), (-2, 3), (-1, 4), (0, 5), (1, 4), (2, 4)],
                /*22*/ [(-3, 11), (-2, 4), (-1, 4), (0, 5), (1, 4), (2, 4)],
                /*23*/ [(-3, 12), (-2, 4), (-1, 4), (0, 5), (1, 4), (2, 4)],
                /*24*/ [(-3, 13), (-2, 4), (-1, 4), (0, 5), (1, 4), (2, 4)],
                /*25*/ [(-3, 14), (-2, 4), (-1, 4), (0, 5), (1, 4), (2, 4)],
                /*26*/ [(-3, 15), (-2, 4), (-1, 4), (0, 5), (1, 4), (2, 4)],
                /*27*/ [(-3, 16), (-2, 4), (-1, 4), (0, 5), (1, 4), (2, 4)],
                /*28*/ [(-3, 17), (-2, 4), (-1, 4), (0, 5), (1, 4), (2, 4)],
                /*29*/ [(-3, 18), (-2, 4), (-1, 4), (0, 5), (1, 4), (2, 4)],
                /*30*/ [(-3, 19), (-2, 4), (-1, 4), (0, 5), (1, 4), (2, 4)],
                /*31*/ [(-3, 20), (-2, 4), (-1, 4), (0, 5), (1, 4), (2, 4)],
                /*32*/ [(-3, 21), (-2, 4), (-1, 4), (0, 5), (1, 4), (2, 4)],
                /*33*/ [(-3, 22), (-2, 4), (-1, 4), (0, 5), (1, 4), (2, 4)],
                /*34*/ [(-3, 23), (-2, 4), (-1, 4), (0, 5), (1, 4), (2, 4)],
                /*35*/ [(-3, 23), (-2, 4), (-1, 4), (0, 6), (1, 5), (2, 4)],
                /*36*/ [(-3, 23), (-2, 4), (-1, 4), (0, 7), (1, 6), (2, 5)],
                /*37*/ [(-3, 23), (-2, 5), (-1, 4), (0, 7), (1, 6), (2, 6)],
                /*38*/ [(-3, 23), (-2, 5), (-1, 5), (0, 7), (1, 6), (2, 6)],
                /*39*/ [(-3, 23), (-2, 5), (-1, 6), (0, 7), (1, 6), (2, 6)],
                /*40*/ [(-3, 23), (-2, 6), (-1, 6), (0, 7), (1, 6), (2, 6)],
                /*41*/ [(-3, 24), (-2, 6), (-1, 6), (0, 7), (1, 6), (2, 6)],
                /*42*/ [(-3, 25), (-2, 6), (-1, 6), (0, 7), (1, 6), (2, 6)],
                /*43*/ [(-3, 26), (-2, 6), (-1, 6), (0, 7), (1, 6), (2, 6)],
                /*44*/ [(-3, 27), (-2, 6), (-1, 6), (0, 7), (1, 6), (2, 6)],
                /*45*/ [(-3, 28), (-2, 6), (-1, 6), (0, 7), (1, 6), (2, 6)],
                /*46*/ [(-3, 29), (-2, 6), (-1, 6), (0, 7), (1, 6), (2, 6)],
                /*47*/ [(-3, 30), (-2, 6), (-1, 6), (0, 7), (1, 6), (2, 6)],
                /*48*/ [(-3, 31), (-2, 6), (-1, 6), (0, 7), (1, 6), (2, 6)],
                /*49*/ [(-3, 32), (-2, 6), (-1, 6), (0, 7), (1, 6), (2, 6)],
                /*50*/ [(-3, 33), (-2, 6), (-1, 6), (0, 7), (1, 6), (2, 6)]
                // From here data is missing.
            ];

            _conLevels = ConLevelUtility.BuildGrid(data);
        }

        public static int GetConLevel(int userLevel, int targetLevel)
        {
            return ConLevelUtility.GetConLevel(_conLevels, userLevel, targetLevel);
        }

        public static ConColor GetConColor(int conLevel)
        {
            return ConLevelUtility.GetConColor(conLevel);
        }
    }

    public enum ConColor
    {
        Unknown = int.MinValue,
        Grey = -3,
        Green = -2,
        Blue = -1,
        Yellow = 0,
        Orange = 1,
        Red = 2,
        Purple = 3
    }
}
