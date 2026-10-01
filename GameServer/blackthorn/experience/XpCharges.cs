using System;
using System.Collections.Generic;

namespace Blackthorn.GS.Experience
{
    public readonly record struct XpCampSpawn(string Id, ushort ZoneId, int X, int Y, int Z, int Level);

    public static class XpCampClusterer
    {
        public static List<List<int>> BuildCamps(IReadOnlyList<XpCampSpawn> spawns, int radius, int levelTolerance, int minimumSize)
        {
            List<List<int>> camps = new();

            if (spawns == null || spawns.Count == 0 || radius <= 0 || levelTolerance < 0 || minimumSize <= 0)
                return camps;

            int[] sortedIndexes = new int[spawns.Count];

            for (int i = 0; i < sortedIndexes.Length; i++)
                sortedIndexes[i] = i;

            Array.Sort(sortedIndexes, (left, right) => Compare(spawns[left], spawns[right]));
            long radiusSquared = (long)radius * radius;
            // A camp is a connected component of nearby, level-compatible spawns.
            // Index every spawn, rather than only camp anchors, so chains and bridges work.
            Dictionary<GridCell, List<int>> indexesByCell = new();
            int[] parents = new int[spawns.Count];

            for (int sortedIndex = 0; sortedIndex < sortedIndexes.Length; sortedIndex++)
            {
                int candidateIndex = sortedIndexes[sortedIndex];
                XpCampSpawn candidate = spawns[candidateIndex];
                parents[candidateIndex] = candidateIndex;
                GridCell candidateCell = GridCell.For(candidate, radius);

                for (int deltaX = -1; deltaX <= 1; deltaX++)
                {
                    for (int deltaY = -1; deltaY <= 1; deltaY++)
                    {
                        for (int deltaZ = -1; deltaZ <= 1; deltaZ++)
                        {
                            GridCell neighboringCell = new(candidate.ZoneId, candidateCell.X + deltaX, candidateCell.Y + deltaY, candidateCell.Z + deltaZ);

                            if (!indexesByCell.TryGetValue(neighboringCell, out List<int> nearbyIndexes))
                                continue;

                            for (int nearbyIndex = 0; nearbyIndex < nearbyIndexes.Count; nearbyIndex++)
                            {
                                int memberIndex = nearbyIndexes[nearbyIndex];
                                XpCampSpawn member = spawns[memberIndex];

                                if (Math.Abs(member.Level - candidate.Level) <= levelTolerance && DistanceSquared(member, candidate) <= radiusSquared)
                                    Union(parents, memberIndex, candidateIndex);
                            }
                        }
                    }
                }

                if (!indexesByCell.TryGetValue(candidateCell, out List<int> cellIndexes))
                {
                    cellIndexes = new List<int>();
                    indexesByCell.Add(candidateCell, cellIndexes);
                }

                cellIndexes.Add(candidateIndex);
            }

            Dictionary<int, List<int>> campsByRoot = new();

            for (int sortedIndex = 0; sortedIndex < sortedIndexes.Length; sortedIndex++)
            {
                int spawnIndex = sortedIndexes[sortedIndex];
                int root = FindRoot(parents, spawnIndex);

                if (!campsByRoot.TryGetValue(root, out List<int> camp))
                {
                    camp = new List<int>();
                    campsByRoot.Add(root, camp);
                    camps.Add(camp);
                }

                camp.Add(spawnIndex);
            }

            for (int i = camps.Count - 1; i >= 0; i--)
            {
                if (camps[i].Count < minimumSize)
                    camps.RemoveAt(i);
            }

            return camps;
        }

        private static int FindRoot(int[] parents, int index)
        {
            while (parents[index] != index)
            {
                parents[index] = parents[parents[index]];
                index = parents[index];
            }

            return index;
        }

        private static void Union(int[] parents, int left, int right)
        {
            int leftRoot = FindRoot(parents, left);
            int rightRoot = FindRoot(parents, right);

            if (leftRoot != rightRoot)
                parents[rightRoot] = leftRoot;
        }

        private static long DistanceSquared(XpCampSpawn left, XpCampSpawn right)
        {
            long deltaX = left.X - (long)right.X;
            long deltaY = left.Y - (long)right.Y;
            long deltaZ = left.Z - (long)right.Z;
            return deltaX * deltaX + deltaY * deltaY + deltaZ * deltaZ;
        }

        private static int Compare(XpCampSpawn left, XpCampSpawn right)
        {
            int result = left.ZoneId.CompareTo(right.ZoneId);
            if (result != 0) return result;
            result = left.X.CompareTo(right.X);
            if (result != 0) return result;
            result = left.Y.CompareTo(right.Y);
            if (result != 0) return result;
            result = left.Z.CompareTo(right.Z);
            if (result != 0) return result;
            result = left.Level.CompareTo(right.Level);
            if (result != 0) return result;
            return string.Compare(left.Id, right.Id, StringComparison.Ordinal);
        }

        private readonly record struct GridCell(ushort ZoneId, int X, int Y, int Z)
        {
            public static GridCell For(XpCampSpawn spawn, int cellSize)
            {
                return new GridCell(spawn.ZoneId, FloorDivide(spawn.X, cellSize), FloorDivide(spawn.Y, cellSize), FloorDivide(spawn.Z, cellSize));
            }

            private static int FloorDivide(int value, int divisor)
            {
                int quotient = value / divisor;
                return value < 0 && value % divisor != 0 ? quotient - 1 : quotient;
            }
        }
    }

    public sealed class XpChargeState
    {
        private double _regenerationProgress;

        public XpChargeState(int memberCount, int maximumCharges)
        {
            MemberCount = Math.Max(1, memberCount);
            MaximumCharges = Math.Max(0, maximumCharges);
            Charges = MaximumCharges;
        }

        public int MemberCount { get; }
        public int MaximumCharges { get; }
        public int Charges { get; private set; }
        internal double RegenerationProgress => _regenerationProgress;

        public bool TryConsume()
        {
            if (Charges <= 0)
                return false;

            Charges--;
            return true;
        }

        public int Advance(double elapsedSeconds, int aliveMembers, XpChargeRegenerationSettings settings)
        {
            if (elapsedSeconds <= 0 || settings == null || Charges >= MaximumCharges)
                return 0;

            aliveMembers = Math.Clamp(aliveMembers, 0, MemberCount);

            if (aliveMembers == 0)
                return 0;

            double alivePercent = aliveMembers * 100.0 / MemberCount;
            int intervalSeconds = settings.GetIntervalSeconds(alivePercent);

            if (intervalSeconds <= 0)
                return 0;

            _regenerationProgress += elapsedSeconds / intervalSeconds;
            int generated = Math.Min(MaximumCharges - Charges, (int)_regenerationProgress);

            if (generated <= 0)
                return 0;

            Charges += generated;
            _regenerationProgress -= generated;

            if (Charges >= MaximumCharges)
                _regenerationProgress = 0;

            return generated;
        }
    }

    public sealed class XpChargeRegenerationSettings
    {
        public XpChargeRegenerationSettings(int above80Seconds, int above60Seconds, int above40Seconds, int above0Seconds)
        {
            Above80Seconds = above80Seconds;
            Above60Seconds = above60Seconds;
            Above40Seconds = above40Seconds;
            Above0Seconds = above0Seconds;
        }

        public int Above80Seconds { get; }
        public int Above60Seconds { get; }
        public int Above40Seconds { get; }
        public int Above0Seconds { get; }

        public int GetIntervalSeconds(double alivePercent)
        {
            if (alivePercent > 80) return Above80Seconds;
            if (alivePercent > 60) return Above60Seconds;
            if (alivePercent > 40) return Above40Seconds;
            if (alivePercent > 0) return Above0Seconds;
            return 0;
        }
    }

    public static class XpChargeRewardCalculator
    {
        public static long Calculate(long yellowExperience, int recipientCount, double contributionPercent, long perPlayerCap,
            int downlevelPenaltyPercent, long xpPointsBonusPercent, double xpRate, double[] configuredGroupFactors)
        {
            if (yellowExperience <= 0 || recipientCount <= 0 || contributionPercent <= 0 || perPlayerCap <= 0 || xpRate <= 0)
                return 0;

            long sharedExperience = DOL.GS.ServerRules.GroupExperienceScaling.Scale(yellowExperience, recipientCount, configuredGroupFactors) / recipientCount;
            sharedExperience = Math.Min(sharedExperience, perPlayerCap);
            sharedExperience = (long)(sharedExperience * Math.Min(1.0, contributionPercent));
            downlevelPenaltyPercent = Math.Clamp(downlevelPenaltyPercent, 0, 100);
            sharedExperience = sharedExperience * (100 - downlevelPenaltyPercent) / 100;

            if (xpPointsBonusPercent != 0)
                sharedExperience += sharedExperience * xpPointsBonusPercent / 100;

            return Math.Max(0, (long)(sharedExperience * xpRate));
        }
    }

    public static class XpChargeExperienceSource
    {
        public const string Name = "xpCharge";

        public static (long PrimaryExperience, long XpChargeExperience) Split(long totalExperience, long appliedXpChargeExperience)
        {
            long xpChargeExperience = Math.Clamp(appliedXpChargeExperience, 0, Math.Max(0, totalExperience));
            return (totalExperience - xpChargeExperience, xpChargeExperience);
        }
    }
}
