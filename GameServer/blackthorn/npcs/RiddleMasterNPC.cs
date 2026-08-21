using System;
using System.Text;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    [NPCGuildScript("Riddle Master")]
    public class RiddleMasterNPC : GameNPC
    {
        private const string PendingRiddleProperty = "RiddleMaster.PendingRiddle";
        private const string LastRewardProperty = "RiddleMaster.LastRewardTick";
        private const long RewardCooldownMs = 20L * 60 * 60 * 1000;

        private static readonly (string Riddle, string[] Answers)[] Riddles =
        {
            ("Three of my kind each realm must guard, high in a frontier keep. Lose me and your magic wanes; steal me back from enemy sleep. What am I?",
                new[] { "relic", "relics" }),
            ("Rams will batter at my doors and climbers scale my wall. Raise your banner over me and watch your rivals fall. What am I?",
                new[] { "keep", "keeps", "castle" }),
            ("No sun nor moon has ever shone within my halls of stone. Only the realm that earns the right may claim my demon throne. What am I?",
                new[] { "darkness falls", "darkness falls dungeon", "df" }),
            ("Pay my keeper half a crown and climb up at my side; I run the same old road each day through sunshine and through rain. What am I?",
                new[] { "horse", "horses", "stable horse" }),
            ("Here the three realms meet in war where keeps and towers stand. Blood-soaked ground, no peace is found, forever contested land. What am I?",
                new[] { "frontier", "the frontier", "new frontiers" }),
            ("A shimmering circle, conjured bright beside the border keep. Speak your destination true and far away you'll leap. What am I?",
                new[] { "portal", "portals", "portal ceremony" }),
            ("Hammers sing upon my face while metal glows cherry-red. From sweat and spark my children born: the blade, the helm, the head. What am I?",
                new[] { "anvil", "forge" }),
            ("Buy me with coin, adorn my walls, store your treasures deep. Outside my door the merchants hawk while neighbors' chimneys sleep. What am I?",
                new[] { "house", "home" }),
            ("My hoard is gold, my breath is flame, my lair in mountains cold. Bring forty friends with blade and spell, or so the bards have told. What am I?",
                new[] { "dragon", "dragons" }),
            ("A kingdom drowned beneath the waves, its trials still remain. Dive down deep and prove your worth to break the ancient chain. What am I?",
                new[] { "atlantis" }),
            ("From fallen demons of the deep I drop into your hand. Trade me to a collector for wares across the land. What am I?",
                new[] { "seal", "seals", "dreaded seal", "dreaded seals" }),
            ("Drink deep of me and start anew, unlearn the paths you chose. Scholars sell me, dear and rare, to fix what skill froze. What am I?",
                new[] { "respec", "respec potion", "respec stone" })
        };

        public override bool AddToWorld()
        {
            Name = "Riddlesworth";
            GuildName = "Riddle Master";
            Model = 22;
            Level = 50;
            Flags |= eFlags.PEACE;
            return base.AddToWorld();
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            TurnTo(player, 5000);

            if (TryGetPendingRiddle(player, out int riddleIndex))
            {
                SayTo(player, eChatLoc.CL_PopupWindow,
                    $"Back again, {player.Name}? Still pondering?\n\n{Riddles[riddleIndex].Riddle}\n\nWhisper me your answer, or [Give Up].");
                return true;
            }

            SayTo(player, eChatLoc.CL_PopupWindow,
                $"Ahoy, {player.Name}! I am Riddlesworth, collector of conundrums.\n\nSolve one of my riddles and I shall fill your purse. Answer poorly and face my mockery!\n\n[Riddle]");
            return true;
        }

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (source is not GamePlayer player || !base.WhisperReceive(source, text))
                return false;

            string choice = Normalize(text);

            if (choice == "riddle")
            {
                AskRiddle(player);
                return true;
            }

            if (choice == "give up" || choice == "giveup")
            {
                RevealAnswer(player);
                return true;
            }

            if (TryGetPendingRiddle(player, out int riddleIndex))
            {
                CheckAnswer(player, riddleIndex, choice);
                return true;
            }

            SayTo(player, eChatLoc.CL_PopupWindow, "Riddles first, chatter later! [Riddle]");
            return true;
        }

        private void AskRiddle(GamePlayer player)
        {
            int current = GetPendingRiddleIndex(player);
            int next = Util.Random(Riddles.Length - 1);

            if (Riddles.Length > 1)
            {
                while (next == current)
                    next = Util.Random(Riddles.Length - 1);
            }

            player.TempProperties.SetProperty(PendingRiddleProperty, next + 1);

            SayTo(player, eChatLoc.CL_PopupWindow,
                $"{Riddles[next].Riddle}\n\nWhisper me the answer when you know it, or tell me to [Give Up].");
        }

        private void CheckAnswer(GamePlayer player, int riddleIndex, string answer)
        {
            if (string.IsNullOrEmpty(answer))
            {
                SayTo(player, eChatLoc.CL_PopupWindow, "Silence solves nothing! Whisper me an answer, or [Give Up].");
                return;
            }

            string[] accepted = Riddles[riddleIndex].Answers;

            if (IsCorrect(answer, accepted))
            {
                player.TempProperties.RemoveProperty(PendingRiddleProperty);
                AwardPlayer(player);
                return;
            }

            switch (Util.Random(3))
            {
                case 0:
                    SayTo(player, eChatLoc.CL_PopupWindow, $"{answer}? Ha! Not even close. Think harder!");
                    break;
                case 1:
                    SayTo(player, eChatLoc.CL_PopupWindow, "Wrong! My grandmother guesses better than that.");
                    break;
                default:
                    SayTo(player, eChatLoc.CL_PopupWindow, "Nope! Try again, or [Give Up] like a quitter.");
                    break;
            }
        }

        private void RevealAnswer(GamePlayer player)
        {
            if (!TryGetPendingRiddle(player, out int riddleIndex))
            {
                SayTo(player, eChatLoc.CL_PopupWindow, "You have no riddle to abandon! [Riddle]");
                return;
            }

            player.TempProperties.RemoveProperty(PendingRiddleProperty);
            SayTo(player, eChatLoc.CL_PopupWindow,
                $"The answer was: {Riddles[riddleIndex].Answers[0]}!\n\nCome back when you are wiser. [Riddle]");
        }

        private void AwardPlayer(GamePlayer player)
        {
            long lastReward = player.TempProperties.GetProperty<long>(LastRewardProperty);
            bool canReward = GameLoop.GameLoopTime - lastReward >= RewardCooldownMs;

            if (canReward)
            {
                long reward = 1000L * (player.Level + 10);
                player.AddMoney(EMoneySource.TaskReward, reward, "You receive {0} for solving the riddle!");
                player.TempProperties.SetProperty(LastRewardProperty, GameLoop.GameLoopTime);
                SayTo(player, eChatLoc.CL_PopupWindow,
                    $"Correct! Well solved, {player.Name}. Your wit has earned you a purse of coin!\n\nCome back tomorrow for another chance at riches. [Riddle]");
            }
            else
            {
                SayTo(player, eChatLoc.CL_PopupWindow,
                    $"Correct! But you have already claimed your prize today, clever one.\n\nReturn tomorrow for more coin. [Riddle]");
            }
        }

        private static bool IsCorrect(string answer, string[] accepted)
        {
            if (Array.IndexOf(accepted, answer) >= 0)
                return true;

            string[] words = answer.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            foreach (string word in words)
            {
                string candidate = word.Length > 1 && word[word.Length - 1] == 's'
                    ? word.Substring(0, word.Length - 1)
                    : word;

                if (Array.IndexOf(accepted, candidate) >= 0)
                    return true;
            }

            return false;
        }

        private static string Normalize(string text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;

            StringBuilder sb = new(text.Length);

            foreach (char c in text)
            {
                if (char.IsLetterOrDigit(c) || c == ' ')
                    sb.Append(char.ToLowerInvariant(c));
            }

            string normalized = sb.ToString().Trim();

            while (normalized.Contains("  "))
                normalized = normalized.Replace("  ", " ");

            if (normalized.StartsWith("the "))
                normalized = normalized.Substring(4);
            else if (normalized.StartsWith("a ") || normalized.StartsWith("an "))
                normalized = normalized.Substring(normalized.IndexOf(' ') + 1);

            return normalized.Trim();
        }

        private static int GetPendingRiddleIndex(GamePlayer player)
        {
            return player.TempProperties.GetProperty<int>(PendingRiddleProperty) - 1;
        }

        private static bool TryGetPendingRiddle(GamePlayer player, out int riddleIndex)
        {
            riddleIndex = GetPendingRiddleIndex(player);
            return riddleIndex >= 0 && riddleIndex < Riddles.Length;
        }
    }
}
