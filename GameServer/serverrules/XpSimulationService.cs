using System;
using System.Collections.Generic;
using DOL.GS.ServerProperties;

namespace DOL.GS.ServerRules
{
    public static class XpSimulationService
    {
        public sealed class MemberInput
        {
            public int Level { get; set; }
            public int ClassId { get; set; }
            public long Experience { get; set; } = -1;
        }

        public sealed class Request
        {
            public List<MemberInput> Members { get; set; }
            public int CampBonusPercent { get; set; }
            public double XpRate { get; set; } = 1.0;
            public string MonsterColor { get; set; }
            public int MonsterCount { get; set; } = 1;
        }

        public sealed class MemberResult
        {
            public int ClassId { get; set; }
            public int StartingLevel { get; set; }
            public int Level { get; set; }
            public long StartingExperience { get; set; }
            public long Experience { get; set; }
            public long XpGained { get; set; }
            public double LevelProgress { get; set; }
        }

        public sealed class Result
        {
            public int MonstersKilled { get; set; }
            public long GroupXpGained { get; set; }
            public List<MemberResult> Members { get; set; }
        }

        public static Result Simulate(Request request)
        {
            if (request?.Members == null || request.Members.Count < 1 || request.Members.Count > 8)
                throw new ArgumentException("Group composition must contain between 1 and 8 members.");
            if (request.CampBonusPercent < 0 || request.CampBonusPercent > 60)
                throw new ArgumentException("Camp bonus must be between 0 and 60 percent.");
            if (request.XpRate < 0.5 || request.XpRate > 1.5)
                throw new ArgumentException("XP rate must be between 0.5 and 1.5.");
            if (request.MonsterCount < 1 || request.MonsterCount > 100)
                throw new ArgumentException("Monster count must be between 1 and 100.");

            ConColor color = ParseColor(request.MonsterColor);
            int count = request.Members.Count;
            var experience = new long[count];
            var startingExperience = new long[count];
            var startingLevels = new int[count];
            var classIds = new int[count];

            for (int i = 0; i < count; i++)
            {
                MemberInput member = request.Members[i];
                if (member.Level < 1 || member.Level > GamePlayer.MAX_LEVEL || member.ClassId <= 0)
                    throw new ArgumentException($"Member {i + 1} has an invalid level or class.");

                long floor = GamePlayer.GetExperienceAmountForLevel(member.Level - 1);
                long ceiling = GamePlayer.GetExperienceAmountForLevel(member.Level);
                long value = member.Experience < 0 ? floor : member.Experience;
                if (value < floor || value > ceiling)
                    throw new ArgumentException($"Member {i + 1} experience does not match their level.");

                experience[i] = startingExperience[i] = value;
                startingLevels[i] = member.Level;
                classIds[i] = member.ClassId;
            }

            int uniqueClasses = CountUniqueClasses(classIds);
            int monstersKilled = 0;

            for (int kill = 0; kill < request.MonsterCount; kill++)
            {
                int highestLevel = 1;
                var levels = new int[count];
                for (int i = 0; i < count; i++)
                {
                    levels[i] = Math.Min(GamePlayer.MAX_LEVEL, GamePlayer.GetLevelForExp(experience[i]) + 1);
                    highestLevel = Math.Max(highestLevel, levels[i]);
                }

                int mobLevel = Math.Max(1, CharacterConLevelGrid.GetLevelFromCharacterConLevel(highestLevel, (int)color));
                for (int i = 0; i < count; i++)
                {
                    if (levels[i] >= GamePlayer.MAX_LEVEL)
                        continue;

                    long reward = CalculateReward(levels[i], highestLevel, mobLevel, count, uniqueClasses,
                        request.CampBonusPercent / 100.0, request.XpRate, color);
                    experience[i] = Math.Min(GamePlayer.GetExperienceAmountForLevel(GamePlayer.MAX_LEVEL - 1), experience[i] + reward);
                }
                monstersKilled++;
            }

            var result = new Result { MonstersKilled = monstersKilled, Members = new List<MemberResult>(count) };
            for (int i = 0; i < count; i++)
            {
                int level = Math.Min(GamePlayer.MAX_LEVEL, GamePlayer.GetLevelForExp(experience[i]) + 1);
                long floor = GamePlayer.GetExperienceAmountForLevel(level - 1);
                long ceiling = level >= GamePlayer.MAX_LEVEL ? floor : GamePlayer.GetExperienceAmountForLevel(level);
                long gained = experience[i] - startingExperience[i];
                result.GroupXpGained += gained;
                result.Members.Add(new MemberResult
                {
                    ClassId = classIds[i], StartingLevel = startingLevels[i], Level = level,
                    StartingExperience = startingExperience[i], Experience = experience[i], XpGained = gained,
                    LevelProgress = level >= GamePlayer.MAX_LEVEL ? 1 : (double)(experience[i] - floor) / (ceiling - floor)
                });
            }
            return result;
        }

        private static long CalculateReward(int playerLevel, int highestLevel, int mobLevel, int memberCount,
            int uniqueClasses, double campBonus, double xpRate, ConColor selectedColor)
        {
            if (selectedColor == ConColor.Grey)
                return 0;

            long mobXp = GameServer.ServerRules.GetExperienceForLiving(mobLevel);
            long baseXp;

            if (memberCount == 1)
                baseXp = mobXp;
            else
            {
                long challengeXp = mobXp;
                ConColor playerColor = CharacterConLevelGrid.GetConColor(CharacterConLevelGrid.GetConLevel(playerLevel, mobLevel));
                ConColor threshold = memberCount >= 4 ? ConColor.Orange : ConColor.Yellow;

                if (selectedColor < threshold && playerLevel != highestLevel && playerColor > selectedColor)
                {
                    int adjustedLevel = Math.Max(1, CharacterConLevelGrid.GetLevelFromCharacterConLevel(playerLevel, (int)selectedColor));
                    challengeXp = GameServer.ServerRules.GetExperienceForLiving(adjustedLevel);
                }
                baseXp = GroupExperienceScaling.Scale(challengeXp, memberCount, Properties.GROUP_XP_SCALING);
            }

            long cap = (long)(GameServer.ServerRules.GetExperienceForLiving(playerLevel) * Properties.XP_CAP_PERCENT / 100.0);
            baseXp = Math.Min(baseXp, cap);
            if (playerLevel > 4)
                baseXp = (long)(baseXp * xpRate);

            long camp = (long)(baseXp * campBonus);
            double compositionBonus = memberCount == 1 ? Properties.SOLO_XP_BONUS : uniqueClasses * Properties.UNIQUE_CLASS_XP_BONUS;
            long group = (long)(baseXp * compositionBonus);
            return baseXp + camp + group;
        }

        private static int CountUniqueClasses(int[] classIds)
        {
            var seen = new HashSet<int>();
            for (int i = 0; i < classIds.Length; i++) seen.Add(classIds[i]);
            return seen.Count;
        }

        private static ConColor ParseColor(string value) => value?.Trim().ToLowerInvariant() switch
        {
            "grey" or "gray" => ConColor.Grey,
            "green" => ConColor.Green,
            "blue" => ConColor.Blue,
            "yellow" => ConColor.Yellow,
            "orange" => ConColor.Orange,
            "red" => ConColor.Red,
            "purple" or "purp" => ConColor.Purple,
            _ => throw new ArgumentException("Monster color must be grey, green, blue, yellow, orange, red, or purple.")
        };
    }
}
