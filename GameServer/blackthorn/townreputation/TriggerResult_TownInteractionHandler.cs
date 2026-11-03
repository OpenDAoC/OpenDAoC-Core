using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DOL.GS.PacketHandler;

namespace Blackthorn.GS
{
    public  class TriggerResult_TownInteractionHandler : TriggerResultHandler
    {
        /// <summary>
        /// The property key used to track the last time this NPC spoke to a specific player
        /// </summary>
        private const string LAST_INTERACTION_PROPERTY = "LastTownInteraction_";
        
        /// <summary>
        /// Cooldown time in milliseconds (30 seconds)
        /// </summary>
        private const int INTERACTION_COOLDOWN = 30 * 1000;

        public override void Handle(BTPlayer player, Trigger trigger, EventArgs args, string data)
        {
            GameNPC npc = Trigger.NPCFromEventArgs(args);
            if (npc == null)
            {
                return;
            }
            if (npc.LocalTownController == null)
            {
                return;
            }
            if (npc.CanShowOneQuest(player)) return; //no interactions from npcs with quests, feels too dd
            if (npc.CanShowInteractIndicator(player)) return; //no interactions from npcs with quests, feels too dd


            if (player == null) player = Trigger.PlayerFromEventArgs(args);
            if (player == null)
            {
                return;
            }

            // Keep the per-NPC cooldown behavior, but discard expired keys first. Without this,
            // a player that talks to many different NPCs retained one TempProperty entry forever.
            long currentTime = GameLoop.GameLoopTime;
            foreach (string property in player.TempProperties.GetAllProperties())
            {
                if (!property.StartsWith(LAST_INTERACTION_PROPERTY, StringComparison.Ordinal))
                    continue;

                long previous = player.TempProperties.GetProperty<long>(property, 0);
                if (previous <= 0 || currentTime - previous >= INTERACTION_COOLDOWN)
                    player.TempProperties.RemoveProperty(property);
            }

            // Check cooldown for this NPC.
            string cooldownKey = LAST_INTERACTION_PROPERTY + npc.InternalID;
            long lastInteractionTime = player.TempProperties.GetProperty<long>(cooldownKey, 0);
            
            // If the cooldown hasn't expired, don't interact
            if (lastInteractionTime > 0 && (currentTime - lastInteractionTime) < INTERACTION_COOLDOWN)
            {
                return;
            }

            int playerInfluence = player.GetEntityInfluence(npc.LocalTownController.Name);
            //player.Out.SendMessage($"You currently have {playerInfluence} influence in this place", DOL.GS.PacketHandler.eChatType.CT_Advise, DOL.GS.PacketHandler.eChatLoc.CL_ChatWindow);

            // Get dialogues based on player's realm
            List<(string message, string emote)> dialogues;
            switch (player.Realm)
            {
                case DOL.GS.eRealm.Albion:
                    dialogues = NPCDialogueManager.GetAlbionDialogues(playerInfluence);
                    break;
                case DOL.GS.eRealm.Midgard:
                    dialogues = NPCDialogueManager.GetMidgardDialogues(playerInfluence);
                    break;
                case DOL.GS.eRealm.Hibernia:
                    dialogues = NPCDialogueManager.GetHiberniaDialogues(playerInfluence);
                    break;
                default:
                    dialogues = NPCDialogueManager.GetMidgardDialogues(playerInfluence); // Default fallback
                    break;
            }

            (string message, string emote) random = dialogues[Util.Random(0, dialogues.Count - 1)];
            
            // Convert string emote to eEmote enum and perform the emote
            eEmote emoteEnum = StringToEmote(random.emote);
            
            // Do the emote if valid
            if (emoteEnum != 0) // 0 is not a valid emote value
            {
                npc.Emote(emoteEnum);
            }

            // Say the message
            npc.Say(random.message);// + $"{dialogues.Count} dialogues");

            // Update the last interaction time for this player-NPC combination
            player.TempProperties.SetProperty(cooldownKey, currentTime);

            //Trigger, type = npc, ownerid = npc_id
            //result = custom
        }
        
        /// <summary>
        /// Converts a string representation of an emote to the corresponding eEmote enum value
        /// </summary>
        /// <param name="emoteString">The string representation of the emote</param>
        /// <returns>The corresponding eEmote enum value, or 0 if no match is found</returns>
        private eEmote StringToEmote(string emoteString)
        {
            if (string.IsNullOrEmpty(emoteString))
                return 0;
                
            // Try to parse the emote string directly to the enum
            if (Enum.TryParse<eEmote>(emoteString, true, out eEmote result))
                return result;
                
            // Handle special cases where the string doesn't match the enum name exactly
            switch (emoteString.ToLower())
            {
                case "beckon": return eEmote.Beckon;
                case "blush": return eEmote.Blush;
                case "bow": return eEmote.Bow;
                case "cheer": return eEmote.Cheer;
                case "clap": return eEmote.Clap;
                case "cry": return eEmote.Cry;
                case "curtsey": return eEmote.Curtsey;
                case "flex": return eEmote.Flex;
                case "blowkiss": case "blow kiss": return eEmote.BlowKiss;
                case "dance": return eEmote.Dance;
                case "laugh": return eEmote.Laugh;
                case "point": return eEmote.Point;
                case "salute": return eEmote.Salute;
                case "bangonshield": case "bang on shield": return eEmote.BangOnShield;
                case "victory": return eEmote.Victory;
                case "wave": return eEmote.Wave;
                case "distract": return eEmote.Distract;
                case "midgardfrenzy": case "midgard frenzy": return eEmote.MidgardFrenzy;
                case "throwdirt": case "throw dirt": return eEmote.ThrowDirt;
                case "stagfrenzy": case "stag frenzy": return eEmote.StagFrenzy;
                case "roar": return eEmote.Roar;
                case "drink": return eEmote.Drink;
                case "ponder": return eEmote.Ponder;
                case "military": return eEmote.Military;
                case "present": return eEmote.Present;
                case "rude": return eEmote.Rude;
                case "taunt": return eEmote.Taunt;
                case "hug": return eEmote.Hug;
                case "letsgo": case "lets go": return eEmote.LetsGo;
                case "meditate": return eEmote.Meditate;
                case "no": return eEmote.No;
                case "raise": return eEmote.Raise;
                case "shrug": return eEmote.Shrug;
                case "slap": return eEmote.Slap;
                case "slit": return eEmote.Slit;
                case "surrender": return eEmote.Surrender;
                case "yes": return eEmote.Yes;
                case "beg": return eEmote.Beg;
                case "induct": return eEmote.Induct;
                case "dismiss": return eEmote.Dismiss;
                case "lvlup": case "level up": return eEmote.LvlUp;
                case "pray": return eEmote.Pray;
                case "bind": return eEmote.Bind;
                case "spellgoboom": case "spell go boom": return eEmote.SpellGoBoom;
                case "knock": return eEmote.Knock;
                case "smile": return eEmote.Smile;
                case "angry": return eEmote.Angry;
                case "talk": return eEmote.Talk;
                case "confused": return eEmote.Confused;
                case "shiver": return eEmote.Shiver;
                case "worship": return eEmote.Worship;
                case "howl": return eEmote.Howl;
                case "cower": return eEmote.Cower;
                default: return 0; // Return 0 if no match is found
            }
        }
    }
}
