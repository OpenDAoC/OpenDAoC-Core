using DOL.GS;
using DOL.GS.Commands;
using System;
using System.Threading.Tasks;

namespace Blackthorn.Commands
{
    /// <summary>
    /// Command to generate personalized quests for players
    /// Usage: /generatepersonalquest [difficulty] [playername] [count]
    /// </summary>
    [CmdAttribute(
        "&generatepersonalquest",
        new string[] { "&genpquest", "&personalquest" },
        ePrivLevel.Player,
        "Generate a personalized quest based on your level and class",
        "/generatepersonalquest - Generate a Medium difficulty quest for yourself\n" +
        "/generatepersonalquest [difficulty] - Generate a quest for yourself (easy/medium/hard/nightmare)\n" +
        "/generatepersonalquest [playername] - Generate a quest for another player (admin only)\n" +
        "/generatepersonalquest [difficulty] [playername] - Generate a quest with difficulty for another player (admin only)\n" +
        "/generatepersonalquest [difficulty] [playername] [count] - Generate multiple quests (admin only)\n" +
        "/generatepersonalquest stats - Show quest generation statistics for yourself")]
    public class GeneratePersonalQuestCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            var player = client.Player;
            if (player == null) return;

            // Handle different command variations
            if (args.Length == 1)
            {
                // No arguments - generate medium difficulty quest for self
                GenerateQuestForSelf(player, Blackthorn.GS.QuestDifficulty.Medium);
            }
            else if (args.Length == 2)
            {
                if (args[1].ToLower() == "stats")
                {
                    // Show statistics
                    ShowQuestStats(player);
                }
                else if (TryParseDifficulty(args[1], out var difficulty))
                {
                    // Generate quest for self with specified difficulty
                    GenerateQuestForSelf(player, difficulty);
                }
                else if (player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
                {
                    // Generate quest for another player (admin only)
                    GenerateQuestForOtherPlayer(player, args[1], Blackthorn.GS.QuestDifficulty.Medium);
                }
                else
                {
                    DisplayMessage(player, "Invalid difficulty or you don't have permission to generate quests for other players.");
                    DisplayMessage(player, "Valid difficulties: easy, medium, hard, nightmare");
                }
            }
            else if (args.Length == 3)
            {
                if (TryParseDifficulty(args[1], out var difficulty))
                {
                    if (player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
                    {
                        // Generate quest for another player with difficulty (admin only)
                        GenerateQuestForOtherPlayer(player, args[2], difficulty);
                    }
                    else
                    {
                        DisplayMessage(player, "You don't have permission to generate quests for other players.");
                    }
                }
                else if (player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM && int.TryParse(args[2], out int count))
                {
                    // Generate multiple quests for another player (admin only)
                    GenerateMultipleQuestsForPlayer(player, args[1], Blackthorn.GS.QuestDifficulty.Medium, count);
                }
                else
                {
                    DisplayMessage(player, "Invalid parameters. Check syntax.");
                }
            }
            else if (args.Length == 4 && player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
            {
                // Generate multiple quests with difficulty for another player (admin only)
                if (TryParseDifficulty(args[1], out var difficulty) && int.TryParse(args[3], out int count))
                {
                    GenerateMultipleQuestsForPlayer(player, args[2], difficulty, count);
                }
                else
                {
                    DisplayMessage(player, "Invalid difficulty or count.");
                }
            }
            else
            {
                DisplaySyntax(client);
            }
        }

        private bool TryParseDifficulty(string difficultyStr, out Blackthorn.GS.QuestDifficulty difficulty)
        {
            difficulty = Blackthorn.GS.QuestDifficulty.Medium;
            
            switch (difficultyStr.ToLower())
            {
                case "easy":
                case "e":
                    difficulty = Blackthorn.GS.QuestDifficulty.Easy;
                    return true;
                case "medium":
                case "med":
                case "m":
                    difficulty = Blackthorn.GS.QuestDifficulty.Medium;
                    return true;
                case "hard":
                case "h":
                    difficulty = Blackthorn.GS.QuestDifficulty.Hard;
                    return true;
                case "nightmare":
                case "nm":
                case "n":
                    difficulty = Blackthorn.GS.QuestDifficulty.Nightmare;
                    return true;
                default:
                    return false;
            }
        }

        private async void GenerateQuestForSelf(GamePlayer player, Blackthorn.GS.QuestDifficulty difficulty = Blackthorn.GS.QuestDifficulty.Medium)
        {
            DisplayMessage(player, $"Generating a personalized {difficulty.ToString().ToLower()} difficulty quest for you...");

            try
            {
                // Check if player can receive quests
                if (!Blackthorn.GS.PlayerQuestService.CanPlayerReceivePersonalizedQuests(player))
                {
                    DisplayMessage(player, "Sorry, no suitable quests can be generated for you in this area at your level.");
                    return;
                }

                var quest = await Blackthorn.GS.PlayerQuestService.GeneratePersonalizedQuestForPlayer(player, difficulty);
                
                if (quest != null)
                {
                    DisplayMessage(player, $"✓ Generated personalized {difficulty} quest: '{quest.Name}'");
                    DisplayMessage(player, $"Quest Level: {quest.MinLevel}-{quest.MaxLevel}");
                    DisplayMessage(player, $"Experience Reward: {quest.RewardXP:N0} XP");
                    DisplayMessage(player, $"Money Reward: {quest.RewardMoney:N0} copper");
                    DisplayMessage(player, "The quest is now available from an NPC in your area!");
                }
                else
                {
                    DisplayMessage(player, "Failed to generate a quest. Please try again or move to a different area.");
                }
            }
            catch (Exception ex)
            {
                DisplayMessage(player, $"Error generating quest: {ex.Message}");
            }
        }

        private async void GenerateQuestForOtherPlayer(GamePlayer adminPlayer, string targetPlayerName, Blackthorn.GS.QuestDifficulty difficulty = Blackthorn.GS.QuestDifficulty.Medium)
        {
            var targetPlayer = ClientService.GetPlayerByPartialName(targetPlayerName, out var _);
            if (targetPlayer == null)
            {
                DisplayMessage(adminPlayer, $"Player '{targetPlayerName}' not found.");
                return;
            }

            DisplayMessage(adminPlayer, $"Generating a personalized {difficulty} quest for {targetPlayer.Name}...");

            try
            {
                var quest = await Blackthorn.GS.PlayerQuestService.GeneratePersonalizedQuestForPlayer(targetPlayer, difficulty);
                
                if (quest != null)
                {
                    DisplayMessage(adminPlayer, $"✓ Generated {difficulty} quest '{quest.Name}' for {targetPlayer.Name}");
                    DisplayMessage(targetPlayer, $"A personalized {difficulty} quest has been generated for you: '{quest.Name}'");
                }
                else
                {
                    DisplayMessage(adminPlayer, $"Failed to generate quest for {targetPlayer.Name}");
                }
            }
            catch (Exception ex)
            {
                DisplayMessage(adminPlayer, $"Error generating quest: {ex.Message}");
            }
        }

        private async void GenerateMultipleQuestsForPlayer(GamePlayer adminPlayer, string targetPlayerName, Blackthorn.GS.QuestDifficulty difficulty, int count)
        {
            if (count < 1 || count > 10)
            {
                DisplayMessage(adminPlayer, "Count must be between 1 and 10.");
                return;
            }

            var targetPlayer = ClientService.GetPlayerByPartialName(targetPlayerName, out var _);
            if (targetPlayer == null)
            {
                DisplayMessage(adminPlayer, $"Player '{targetPlayerName}' not found.");
                return;
            }

            DisplayMessage(adminPlayer, $"Generating {count} personalized {difficulty} quests for {targetPlayer.Name}...");

            try
            {
                var quests = await Blackthorn.GS.PlayerQuestService.GenerateMultiplePersonalizedQuests(targetPlayer, count, difficulty);
                
                DisplayMessage(adminPlayer, $"✓ Generated {quests.Count} {difficulty} quests for {targetPlayer.Name}:");
                foreach (var quest in quests)
                {
                    DisplayMessage(adminPlayer, $"  - {quest.Name} (Level {quest.MinLevel}-{quest.MaxLevel})");
                }

                if (quests.Count > 0)
                {
                    DisplayMessage(targetPlayer, $"{quests.Count} personalized {difficulty} quests have been generated for you!");
                }
            }
            catch (Exception ex)
            {
                DisplayMessage(adminPlayer, $"Error generating quests: {ex.Message}");
            }
        }

        private void ShowQuestStats(GamePlayer player)
        {
            try
            {
                var stats = Blackthorn.GS.PlayerQuestService.GetPlayerQuestStats(player);
                
                DisplayMessage(player, "=== Personal Quest Generation Statistics ===");
                DisplayMessage(player, $"Player: {stats.PlayerName} (Level {stats.PlayerLevel} {stats.PlayerClass})");
                DisplayMessage(player, $"Can Receive Quests: {(stats.CanReceiveQuests ? "Yes" : "No")}");
                DisplayMessage(player, $"Potential Enemies in Area: {stats.PotentialEnemyCount}");
                DisplayMessage(player, $"Potential Quest Givers: {stats.PotentialQuestGiverCount}");
                
                if (stats.UsableItemTypes.Count > 0)
                {
                    DisplayMessage(player, $"Usable Item Types: {string.Join(", ", stats.UsableItemTypes.Take(5))}");
                    if (stats.UsableItemTypes.Count > 5)
                    {
                        DisplayMessage(player, $"  ... and {stats.UsableItemTypes.Count - 5} more");
                    }
                }

                if (stats.CanReceiveQuests)
                {
                    DisplayMessage(player, "You can generate personalized quests in this area!");
                }
                else
                {
                    DisplayMessage(player, "Move to a different area or level up to generate quests.");
                }
            }
            catch (Exception ex)
            {
                DisplayMessage(player, $"Error getting quest statistics: {ex.Message}");
            }
        }
    }
} 