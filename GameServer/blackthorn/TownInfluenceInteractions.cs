using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    /// <summary>
    /// Town reputation tiers based on player influence
    /// </summary>
    public enum TownReputationTier
    {
        Outlaw = -1,        // Negative reputation
        Stranger = 0,       // Neutral / no reputation
        Adventurer = 1,     // +1 influence
        Steward = 2,        // +2 influence
        Patron = 3,         // +3 influence
        Noble = 4,          // +4 influence (requires declared loyalty)
        LordProtector = 5   // +5 influence (requires declared loyalty)
    }

    /// <summary>
    /// Handles interactions between players and NPCs in towns based on player influence
    /// </summary>
    public static class TownInfluenceInteractions
    {
        private static readonly Random random = new Random();
         

        /// <summary>
        /// Gets the player's current reputation tier with a specific entity
        /// </summary>
        /// <param name="player">The player to check</param>
        /// <param name="entityName">The name of the entity/town</param>
        /// <returns>The player's reputation tier with the entity</returns>
        public static TownReputationTier GetPlayerReputationTier(BTPlayer player, string entityName)
        {
            if (player == null || string.IsNullOrEmpty(entityName))
                return TownReputationTier.Stranger;

            // Get the player's influence with this entity
            int influence = player.GetEntityInfluence(entityName);

            // Check if player has declared loyalty to this town (needed for Noble and Lord Protector tiers)
            bool hasDeclaredLoyalty = true;//HasDeclaredLoyalty(player, entityName);

            // Determine tier based on influence value (each tier is 50 points higher than the previous)
            if (influence < 0)
            {
                return TownReputationTier.Outlaw;
            }
            else if (influence >= 250 && hasDeclaredLoyalty)
            {
                return TownReputationTier.LordProtector; // 250+ (requires loyalty)
            }
            else if (influence >= 200 && hasDeclaredLoyalty)
            {
                return TownReputationTier.Noble; // 200+ (requires loyalty)
            }
            else if (influence >= 150)
            {
                return TownReputationTier.Patron; // 150+
            }
            else if (influence >= 100)
            {
                return TownReputationTier.Steward; // 100+
            }
            else if (influence >= 50)
            {
                return TownReputationTier.Adventurer; // 50+
            }
            else
            {
                return TownReputationTier.Stranger; // 0-49
            }
        }

        /// <summary>
        /// Checks if a player has declared loyalty to a specific town
        /// This is a placeholder method - implement based on your loyalty system
        /// </summary>
        /// <param name="player">The player to check</param>
        /// <param name="entityName">The name of the entity/town</param>
        /// <returns>True if the player has declared loyalty to the town</returns>
        private static bool HasDeclaredLoyalty(BTPlayer player, string entityName)
        {
            // TODO: Implement loyalty checking logic
            // This could check a player property, database record, or other loyalty system
            // For now, returning false as a placeholder
            return player.TempProperties.GetProperty<bool>($"LOYALTY_{entityName}");
        }
         

        /// <summary>
        /// Finds the town influence controller for an NPC
        /// </summary>
        /// <param name="npc">The NPC to find the town for</param>
        /// <returns>The town influence controller, or null if not found</returns>
        private static NPCArea_TownInfluence FindTownForNPC(GameNPC npc)
        {
            GameNPC townController = DOL.GS.DynamicQuestGenService.FindTownInfluenceController(
                npc.CurrentRegionID, npc.X, npc.Y, npc.Z);

            return townController as NPCArea_TownInfluence;
        }
         
        /// <summary>
        /// Alerts town guards to attack a player
        /// </summary>
        public static void AlertTownGuards(BTPlayer player, NPCArea_TownInfluence town)
        {
            player.Out.SendMessage("The townsfolk call for the guards!", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            // Find nearby guard NPCs and make them attack the player
            foreach (GameNPC npc in player.GetNPCsInRadius(1000))
            {
                if (npc is GameGuard && npc.Brain is StandardMobBrain brain)
                {
                    brain.AddToAggroList(player, 100);
                    npc.SayTo(player, "Stop right there, criminal!");
                }
            }
        }

        /// <summary>
        /// Gives a random gift to a player based on NPC type
        /// </summary>
        private static void GiveRandomGift(BTPlayer player, GameNPC npc)
        {
            // Implementation would depend on the game's item system
            // This is a placeholder
            player.Out.SendMessage("You received a gift!", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            // Give some money based on NPC type
            int money = 0;

            if (npc is GameMerchant)
            {
                // Merchants give better gifts
                money = 100 + random.Next(100);
                player.Out.SendMessage("You received some coins from the merchant.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else if (npc.Name.ToLower().Contains("guard"))
            {
                // Guards might give useful items (placeholder)
                money = 50 + random.Next(50);
                player.Out.SendMessage("The guard gives you a small pouch of coins.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                // Regular NPCs give modest gifts
                money = 25 + random.Next(75);
                player.Out.SendMessage("You received a small gift.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            player.AddMoney(EMoneySource.Unknown, money);
        }

        /// <summary>
        /// Integrates with the TownTheftSystem to process theft-related interactions
        /// </summary>
        /// <param name="player">The player attempting theft</param>
        /// <param name="npc">The target NPC</param>
        /// <param name="theftType">The type of theft being attempted</param>
        /// <param name="difficulty">The difficulty of the theft</param>
        /// <returns>True if the theft was processed, false otherwise</returns>
        public static bool ProcessTheftAttempt(BTPlayer player, GameNPC npc, TownTheftSystem.TheftType theftType, TownTheftSystem.TheftDifficulty difficulty)
        {
            // This method integrates with the TownTheftSystem
            return TownTheftSystem.AttemptTheft(player, npc, theftType, difficulty);
        }

        #region Random Comments

        private static string GetRandomNegativeComment()
        {
            string[] comments = new string[]
            {
                "I'm watching you...",
                "Don't cause any trouble around here.",
                "I've heard stories about you.",
                "Keep your distance.",
                "I'm not sure I trust you yet.",
                "We don't take kindly to your type around here.",
                "I've got my eye on you, stranger.",
                "Your reputation precedes you, and not in a good way.",
                "You'd better be on your best behavior in our town.",
                "I'll be keeping track of your movements while you're here."
            };

            return comments[random.Next(comments.Length)];
        }

        private static string GetRandomNeutralComment()
        {
            string[] comments = new string[]
            {
                "Good day to you.",
                "Nice weather we're having.",
                "How can I help you today?",
                "Welcome, traveler.",
                "What brings you to our town?",
                "Need something?",
                "Just passing through?",
                "Let me know if you need directions.",
                "We get all sorts through here.",
                "Business or pleasure in our town today?"
            };

            return comments[random.Next(comments.Length)];
        }

        private static string GetRandomPositiveComment()
        {
            string[] comments = new string[]
            {
                "It's always good to see you!",
                "How have you been? We've missed you around here.",
                "Your help has been appreciated by many in town.",
                "You're building quite a reputation here.",
                "The town has been better since you started visiting.",
                "Ah, a friendly face! Welcome back.",
                "People speak well of you here.",
                "Your deeds haven't gone unnoticed.",
                "The town is fortunate to have your support.",
                "You've made quite an impression on the locals."
            };

            return comments[random.Next(comments.Length)];
        }

        private static string GetRandomRespectedComment()
        {
            string[] comments = new string[]
            {
                "It's an honor to serve you!",
                "Everyone in town knows of your deeds.",
                "You've done so much for us, thank you.",
                "Your reputation precedes you, friend.",
                "If you ever need anything, just ask.",
                "Our town owes you a debt of gratitude.",
                "Your exploits are becoming legendary around here.",
                "I've told my family all about your heroic deeds.",
                "We consider you a true friend of our community.",
                "Your continued support means everything to us."
            };

            return comments[random.Next(comments.Length)];
        }

        private static string GetRandomHonoredComment()
        {
            string[] comments = new string[]
            {
                "The hero of our town returns!",
                "I'll tell my children I spoke with you today!",
                "Your legend continues to grow in these parts.",
                "We would not be here without your help.",
                "The town council speaks of naming something after you!",
                "Our most esteemed visitor! What an honor!",
                "Your name will be remembered in our town's history.",
                "Bards sing of your exploits in our tavern every night.",
                "You've changed the fate of our town forever.",
                "There isn't a person here who doesn't know your name."
            };

            return comments[random.Next(comments.Length)];
        }

        #endregion
    }
}