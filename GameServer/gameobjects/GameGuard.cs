using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Scripts;
using DOL.Language;

namespace DOL.GS
{
    public class GameGuard : GameNPC
    {
        public GameGuard() : base()
        {
            SetOwnBrain(new GuardBrain()
            {
                Body = this
            });
        }

        public GameGuard(INpcTemplate template) : base(template)
        {
            SetOwnBrain(new GuardBrain()
            {
                Body = this
            });
        }

        public override IList GetExamineMessages(GamePlayer player)
        {
            IList list = new ArrayList(4);
            list.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameGuard.GetExamineMessages.Examine", 
                                                GetName(0, true, player.Client.Account.Language, this), GetPronoun(0, true, player.Client.Account.Language),
                                                GetAggroLevelString(player, false)));
            return list;
        }
        
        public void ClearChat(GamePlayer player)
        {
            GameObject obj = player.TargetObject;
            player.Out.SendChangeTarget(player);
            player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_PopupWindow);
            player.Out.SendChangeTarget(obj);
        }
        
        public void SendReply(GamePlayer player, string msg)
        {
            player.Out.SendMessage(msg, eChatType.CT_System, eChatLoc.CL_PopupWindow);
        }

        private const int NearbyNpcSearchRadius = 15000;

        private List<GameNPC> GetNearbyNPCs()
        {
            return GetNPCsInRadius(NearbyNpcSearchRadius)
                .Where(npc => npc.ObjectState == eObjectState.Active && npc.IsAlive)
                .OrderBy(npc => npc.Name)
                .ToList();
        }

        public override bool Interact(GamePlayer player)
        {
            // Read before base.Interact: an interact-npc objective completes inside it.
            bool questDirectorDialogue = global::Blackthorn.GS.QuestDirector.QuestDirectorNpcBehaviorService.HasPendingNpcObjective(player, this);

            if (base.Interact(player))
            {
                // base.Interact has already sent the Quest Director dialogue to the popup
                // window; the guard menu below would clear it and print "Hello <name>".
                if (questDirectorDialogue)
                    return true;

                List<GameNPC> nearbyNpcs = GetNearbyNPCs();
                bool hasCraftMasters = nearbyNpcs.Any(npc => npc is CraftNPC);
                bool hasTrainers = nearbyNpcs.Any(npc => npc is GameTrainer);
                
                string msg = $"Hello {player.Name}";
                bool hasTask = KillTask.CheckAvailability(player, this) && KillTask.GetRandomMob(player) != null;
                
                // Check for PvE skulls in player's inventory
                var pveSkulls = GetPvESkulls(player);
                bool hasPvESkulls = pveSkulls.Count > 0;
                
                if (hasTask)
                {
                    msg += ". I have a [task] for you.";
                }

                if (hasPvESkulls)
                {
                    msg += hasPvESkulls && hasTask ? " Also, I " : ". I ";
                    msg += $"see you carry PvE skulls with you ({pveSkulls.Count} skull{(pveSkulls.Count > 1 ? "s" : "")}). I can [exchange skulls] for rewards.";
                }

                msg += "\n\n";

                if ((hasCraftMasters || hasTrainers) && (!hasTask || !hasPvESkulls))
                {
                    msg += "What are you interested in finding?\n";
                }
                else if ((hasCraftMasters || hasTrainers) && (hasTask || hasPvESkulls))
                {
                    msg += "Or perhaps you're interested in finding someone?\n";
                }
                
                if (hasCraftMasters)
                {
                    msg += "-Craft Masters-\n";
                    foreach (GameNPC npc in nearbyNpcs.OrderBy(a => a.GuildName))
                    {
                        if (msg.Contains(npc.GuildName)) continue;
                        if (npc is CraftNPC == false) continue;
                        msg += $"[{npc.GuildName}]\n";
                    }
                }

                List<GameNPC> utilityNPCs = nearbyNpcs.Where(npc =>
                    !msg.Contains(npc.GuildName)
                    && (
                    npc is Recharger
                    || npc is GameMerchant
                    || npc is EtherealOrbsHandInNPC
                    || npc is InlandTeleporter
                    || npc is LiveTeleporter
                    || npc is Enchanter
                    || npc is Blacksmith
                    || npc is GameHealer
                    || npc is AccountVaultKeeper
                    || npc is GameVaultKeeper
                    ) 
                    && npc.GuildName != "Merchant"
                    && !string.IsNullOrEmpty(npc.GuildName)
                ).OrderBy(a => a.GuildName).ToList();

               
                if (hasCraftMasters && hasTrainers)
                {
                    msg += "\n";
                }
                if (hasTrainers)
                {
                    msg += "-Class Trainers-\n";
                    foreach (GameNPC npc in nearbyNpcs.OrderBy(a => a.GuildName))
                    {
                        if (msg.Contains(npc.GuildName)) continue;
                        if (npc is GameTrainer == false) continue;
                        msg += $"[{npc.GuildName}]\n";
                    }
                }
                if (utilityNPCs.Count > 0)
                {
                    msg += "\n";
                    msg += "-Utility-\n";
                    foreach (GameNPC npc in utilityNPCs.OrderBy(a => a.GuildName))
                    {
                        if (msg.Contains(npc.GuildName)) continue;
                        msg += $"[{npc.GuildName}]\n";
                    }
                }
                msg += "\n\n";
                
                if (!HasActiveQuestForThisNPC(player))
                {
                    ClearChat(player);
                }
                
                SendReply(player, msg);
                return true;
            }
            return false;
        }

        public override bool WhisperReceive(GameLiving source, string str)
        {
            if (!base.WhisperReceive(source, str)) return false;
            if (!(source is GamePlayer player)) return false;
            TurnTo(player.X, player.Y, 10000);

            // Handle PvE skull exchange
            if (str.ToLower() == "exchange skulls")
            {
                HandlePvESkullExchange(player);
                return true;
            }

            // Handle individual skull exchange responses
            if (str.ToLower() == "exchange all")
            {
                ExchangeAllSkulls(player);
                return true;
            }

            if (str.ToLower() == "exchange one")
            {
                ExchangeOnSkull(player);
                return true;
            }

            List<GameNPC> nearbyNpcs = GetNearbyNPCs();

            if (str == "Class Trainers")
            {
                string msg = $"Which {str} are you interested in finding?\n";
                foreach (GameNPC npc in nearbyNpcs)
                {
                    if (msg.Contains(npc.GuildName)) continue;
                    if (npc is GameTrainer == false) continue;
                    msg += $"[{npc.GuildName}]\n";
                }
                SendReply(player, msg);
            }
            else if (str == "Craft Masters")
            {
                string msg = $"Which {str} are you interested in finding?\n";
                foreach (GameNPC npc in nearbyNpcs)
                {
                    if (msg.Contains(npc.GuildName)) continue;
                    if (npc is CraftNPC == false) continue;
                    msg += $"[{npc.GuildName}]\n";
                }
                SendReply(player, msg);
            }
            else
            {
                foreach (GameNPC npc in nearbyNpcs)
                {
                    if (npc.GuildName == str)
                    {
                        ushort heading = (ushort)((this.GetHeading(npc) + 4096 - CurrentRegion.CompassHeadingOffset) % 4096);
                        string directionstring = GetDirectionFromHeading(heading);
                        this.SayTo(player, eChatLoc.CL_SystemWindow, npc.Name + " is in the " + directionstring);
                        this.TurnTo(npc, 10000);
                        this.Emote(eEmote.Point);
                        var btplayer = player as BTPlayer;
                        btplayer.FindNPC = npc.Name;
                        btplayer.FindNPCTime = DateTime.UtcNow; ;
                        foreach (GameNPC ff in GetNPCsInRadius(WorldMgr.VISIBILITY_DISTANCE))
                        {
                            player.Out.SendNPCsQuestEffect(ff, ff.GetQuestIndicator(player));
                        }
                        break;
                    }
                }
            }

            return true;
        }

        public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
        {
            if (!(source is GamePlayer player))
                return false;

            // Check if the item is a PvE skull
            if (IsPvESkull(item))
            {
                return HandlePvESkullTurnIn(player, item);
            }

            return base.ReceiveItem(source, item);
        }

        #region PvE Skull Exchange Methods

        private List<DbInventoryItem> GetPvESkulls(GamePlayer player)
        {
            var skulls = new List<DbInventoryItem>();
            if (player.Inventory == null)
                return skulls;

            foreach (DbInventoryItem item in player.Inventory.AllItems)
            {
                if (IsPvESkull(item))
                    skulls.Add(item);
            }
            return skulls;
        }

        private bool IsPvESkull(DbInventoryItem item)
        {
            if (item == null)
                return false;

            return item.Id_nb != null && 
                   (item.Id_nb.StartsWith("pve_skull_") || 
                    item.Id_nb.StartsWith("pve_warrior_skull") ||
                    item.Template?.Id_nb?.StartsWith("pve_skull_") == true ||
                    item.Template?.Id_nb?.StartsWith("pve_warrior_skull") == true);
        }

        private void HandlePvESkullExchange(GamePlayer player)
        {
            var pveSkulls = GetPvESkulls(player);
            if (pveSkulls.Count == 0)
            {
                SendReply(player, "You don't have any PvE skulls to exchange.");
                return;
            }

            string msg = $"I can exchange your skulls for rewards. You have {pveSkulls.Count} skull{(pveSkulls.Count > 1 ? "s" : "")}.\n\n";
            msg += "Exchange options:\n";
            msg += "[Exchange all] - Trade all skulls for gold and experience\n";
            msg += "[Exchange one] - Trade one skull for a smaller reward\n";
            SendReply(player, msg);
        }

        private void ExchangeAllSkulls(GamePlayer player)
        {
            var pveSkulls = GetPvESkulls(player);
            if (pveSkulls.Count == 0)
            {
                SendReply(player, "You don't have any skulls to exchange.");
                return;
            }

            int totalGoldReward = 0;
            long totalExpReward = 0;

            // Remove all skulls and calculate total rewards
            foreach (var skull in pveSkulls)
            {
                player.Inventory.RemoveItem(skull);
                totalGoldReward += CalculateGoldReward(skull);
                totalExpReward += CalculatePvEExperienceReward(skull, player);
            }

            // Bonus for exchanging multiple skulls at once
            if (pveSkulls.Count > 1)
            {
                int bonus = pveSkulls.Count * 10; // 10% bonus per skull
                totalGoldReward = (int)(totalGoldReward * (1 + bonus / 100.0));
                totalExpReward = (long)(totalExpReward * (1 + bonus / 100.0));
            }

            // Give rewards
            player.AddMoney(EMoneySource.SkullReward, totalGoldReward);
            player.GainExperience(eXPSource.Other, totalExpReward);

            // Send messages
            player.Out.SendMessage($"You exchange {pveSkulls.Count} skull{(pveSkulls.Count > 1 ? "s" : "")} for {totalGoldReward} gold and {totalExpReward} experience!",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (pveSkulls.Count > 1)
            {
                player.Out.SendMessage($"You receive a bonus for exchanging multiple skulls!",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            SayTo(player, eChatLoc.CL_SystemWindow, $"Thank you for these trophies, {player.Name}. Your service against the undead is appreciated.");
        }

        private void ExchangeOnSkull(GamePlayer player)
        {
            var pveSkulls = GetPvESkulls(player);
            if (pveSkulls.Count == 0)
            {
                SendReply(player, "You don't have any skulls to exchange.");
                return;
            }

            // Take the first skull
            var skull = pveSkulls[0];
            HandlePvESkullTurnIn(player, skull);
        }

        private bool HandlePvESkullTurnIn(GamePlayer player, DbInventoryItem skull)
        {
            if (!IsPvESkull(skull))
                return false;

            // Remove the skull from player's inventory
            player.Inventory.RemoveItem(skull);

            // Calculate rewards based on skull - reduced compared to RvR
            int goldReward = CalculateGoldReward(skull);
            long expReward = CalculatePvEExperienceReward(skull, player);

            // Give rewards
            player.AddMoney(EMoneySource.SkullReward, goldReward);
            player.GainExperience(eXPSource.Other, expReward);

            // Send messages
            player.Out.SendMessage($"You exchange the {skull.Name} for {goldReward} gold and experiences!",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);

            SayTo(player, eChatLoc.CL_SystemWindow, $"Thank you for this trophy, {player.Name}. Your service against the undead is appreciated.");

            // Small chance for additional reward (lower than RvR)
            if (Util.Chance(25)) // 25% chance (vs 50% in RvR)
            {
                int bonusGold = Math.Max(5, Math.Min(15, player.Level / 10 + 2)); // 2-15 Gold depending on level
                long bonusMoney = Money.GetMoney(0, 0, bonusGold, 0, 0);
                player.AddMoney(EMoneySource.SkullReward, bonusMoney);
                player.Out.SendMessage($"You additionally receive {Money.GetShortString(bonusMoney)} as a bonus!",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            return true;
        }

        private int CalculateGoldReward(DbInventoryItem skull)
        {
            // Base reward calculation - lower than RvR rewards
            return Util.Random(10, 20); // 10 - 20 gold per skull
        }

        private long CalculatePvEExperienceReward(DbInventoryItem skull, GamePlayer player)
        {
            // Calculate 0.033 bubbles per skull
            long expForNextLevel = player.ExperienceForNextLevel;
            long expReward = (long)(expForNextLevel * 0.033); // 33% = 0.33 bubbles

            return expReward;
        }

        #endregion

        public string GetDirectionFromHeading(ushort heading)
        {
            if (heading < 0)
                heading += 4096;
            if (heading >= 3840 || heading <= 256)
                return "South";
            else if (heading > 256 && heading < 768)
                return "South West";
            else if (heading >= 768 && heading <= 1280)
                return "West";
            else if (heading > 1280 && heading < 1792)
                return "North West";
            else if (heading >= 1792 && heading <= 2304)
                return "North";
            else if (heading > 2304 && heading < 2816)
                return "North East";
            else if (heading >= 2816 && heading <= 3328)
                return "East";
            else if (heading > 3328 && heading < 3840)
                return "South East";
            return "";
        }

        public override void FireAmbientSentence(eAmbientTrigger trigger, GameObject living)
        {
            if (trigger != eAmbientTrigger.aggroing)
            {
                base.FireAmbientSentence(trigger, living);
                return;
            }

            string translatableObject = null;

            switch (Realm)
            {
                case eRealm.Albion:
                    translatableObject = "GameGuard.Albion.StartAttackSay";
                    break;
                case eRealm.Midgard:
                    translatableObject = "GameGuard.Midgard.StartAttackSay";
                    break;
                case eRealm.Hibernia:
                    translatableObject = "GameGuard.Hibernia.StartAttackSay";
                    break;
            }

            if (translatableObject == null)
                return;

            Message.MessageToArea(this, $"{Name} says, \"{LanguageMgr.GetTranslation(LanguageMgr.DefaultLanguage, translatableObject)}\"", eChatType.CT_Say, eChatLoc.CL_ChatWindow, 512);
        }
        
        /// <summary>
        /// Checks if the player has an active quest for this NPC
        /// </summary>
        private bool HasActiveQuestForThisNPC(GamePlayer player)
        {
            // Check all active quests
            if (player.QuestList != null && player.QuestList.Count > 0)
            {
                foreach (var questEntry in player.QuestList)
                {
                    AbstractQuest quest = questEntry.Key;

                    if (quest is PlayerRewardQuestProgress dqQuest && dqQuest.CurrentGoal != null)
                    {
                        if (dqQuest.CurrentGoal.ShowQuestInteractIcon(this, player))
                        {
                            return true;
                        }
                        
                        if (dqQuest.FinisherInternalIDs != null && 
                            !string.IsNullOrEmpty(this.InternalID) &&
                            dqQuest.FinisherInternalIDs.Contains(this.InternalID))
                        {
                            return true;
                        }
                    }
                }
            }
            
            return false;
        }
    }
}
