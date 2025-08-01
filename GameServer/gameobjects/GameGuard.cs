using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;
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

        bool hasCraftMasters = false;
        bool hasTrainers = false;
        public override bool Interact(GamePlayer player)
        {
            if (base.Interact(player))
            {
                if (m_NearCache == null)
                {
                    m_NearCache = WorldMgr.GetNPCsCloseToSpot(this.CurrentRegionID, this.X, this.Y, this.Z, 15000).OrderBy(a => a.Name).ToList();
                    hasCraftMasters = m_NearCache.Where(A => A is CraftNPC).ToList().Count > 0;
                    hasTrainers = m_NearCache.Where(A => A is GameTrainer).ToList().Count > 0;
                }
                string msg = $"Hello {player.Name}";
                bool hasTask = KillTask.CheckAvailability(player, this) && KillTask.GetRandomMob(player) != null;
                if (hasTask)
                {
                    msg += ". I have a [task] for you.\n\n";
                    SendReply(player, msg);
                }

                if ((hasCraftMasters || hasTrainers) && !hasTask)
                {
                    msg += ", what are you interested in finding?\n";
                }
                if ((hasCraftMasters || hasTrainers) && hasTask)
                {
                    msg += "Or perhaps you're interested in finding someone?\n";
                }
                if (hasCraftMasters)
                {
                    msg += "-Craft Masters-\n";
                    foreach (GameNPC npc in m_NearCache.OrderBy(a => a.GuildName))
                    {
                        if (msg.Contains(npc.GuildName)) continue;
                        if (npc is CraftNPC == false) continue;
                        msg += $"[{npc.GuildName}]\n";
                    }
                }

                List<GameNPC> utilityNPCs = m_NearCache.Where(npc => 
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
                    foreach (GameNPC npc in m_NearCache.OrderBy(a => a.GuildName))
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
                ClearChat(player);
                SendReply(player, msg);
                return true;
            }
            return false;
        }

        List<GameNPC> m_NearCache = null;
        public override bool WhisperReceive(GameLiving source, string str)
        {
            if (!base.WhisperReceive(source, str)) return false;
            if (!(source is GamePlayer)) return false;
            BTPlayer player = (BTPlayer)source;
            TurnTo(player.X, player.Y, 10000);
            //ClearChat(player);
            if (m_NearCache == null) return true;

            if (str == "Class Trainers")
            {
                string msg = $"Which {str} are you interested in finding?\n";
                foreach (GameNPC npc in m_NearCache)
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
                foreach (GameNPC npc in m_NearCache)
                {
                    if (msg.Contains(npc.GuildName)) continue;
                    if (npc is CraftNPC == false) continue;
                    msg += $"[{npc.GuildName}]\n";
                }
                SendReply(player, msg);
            }
            else
            {
                foreach (GameNPC npc in m_NearCache)
                {
                    if (npc.GuildName == str)
                    {
                        ushort heading = this.GetHeading(npc);
                        string directionstring = GetDirectionFromHeading(heading);
                        this.SayTo(player, eChatLoc.CL_SystemWindow, npc.Name + " is in the " + directionstring);
                        this.TurnTo(npc, 10000);
                        this.Emote(eEmote.Point);

                        player.FindNPC = npc.Name;
                        player.FindNPCTime = DateTime.UtcNow; ;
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

            Message.MessageToArea(this, $"{Name} says, \"{LanguageMgr.GetTranslation(LanguageMgr.DefaultLanguage, translatableObject)}\"", eChatType.CT_Say, eChatLoc.CL_ChatWindow, 512, null);
        }
    }
}
