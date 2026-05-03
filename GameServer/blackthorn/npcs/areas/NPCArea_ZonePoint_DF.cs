using DOL;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.Language;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using DOL.GS.Commands;
using DOL.GS.Keeps;
using DOL.Events;
using JNogueira.Discord.WebhookClient;

namespace Blackthorn.GS
{
    public class NPCArea_ZonePoint_DF : NPCArea_ZonePoint
    {
        public static eRealm DarknessFallOwner = eRealm.None;
        public static eRealm PreviousOwner = eRealm.None;

        public static long GracePeriod = 900 * 1000; //15 mins
        public static long LastRealmSwapTick = 0;
        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            CheckDFOwner();
            GameEventMgr.AddHandler(KeepEvent.KeepTaken, new DOLEventHandler(OnKeepTaken));
        }
        public static void CheckDFOwner()
        {
            int albcount = GameServer.KeepManager.GetKeepCountByRealm(eRealm.Albion);
            int midcount = GameServer.KeepManager.GetKeepCountByRealm(eRealm.Midgard);
            int hibcount = GameServer.KeepManager.GetKeepCountByRealm(eRealm.Hibernia);

            if (albcount > midcount && albcount > hibcount)
            {
                DarknessFallOwner = eRealm.Albion;
            }
            if (midcount > albcount && midcount > hibcount)
            {
                DarknessFallOwner = eRealm.Midgard;
            }
            if (hibcount > midcount && hibcount > albcount)
            {
                DarknessFallOwner = eRealm.Hibernia;
            }
        }
        public static void OnKeepTaken(DOLEvent e, object sender, EventArgs arguments)
        {
            KeepEventArgs args = arguments as KeepEventArgs;
            eRealm realm = (eRealm)args.Keep.Realm;
            if (realm != DarknessFallOwner)
            {
                // TODO send message to chat and discord web hook
                string oldDFOwner = GlobalConstants.RealmToName(DarknessFallOwner);
                int currentDFOwnerTowerCount = GameServer.KeepManager.GetKeepCountByRealm(DarknessFallOwner);
                int challengerOwnerTowerCount = GameServer.KeepManager.GetKeepCountByRealm(realm);
                if (currentDFOwnerTowerCount < challengerOwnerTowerCount)
                {
                    PreviousOwner = DarknessFallOwner;
                    LastRealmSwapTick = GameLoop.GameLoopTime;
                    DarknessFallOwner = realm;
                }

                string messageDFGetControl = string.Format("The forces of {0} have gained access to Darkness Falls!", GlobalConstants.RealmToName(realm));
                string messageDFLostControl = string.Format("{0} will lose access to Darkness Falls in 15 minutes!", oldDFOwner);

                if (oldDFOwner != GlobalConstants.RealmToName(DarknessFallOwner))
                {
                    BroadcastMessage(GetDarknessFallsOwnershipMessage(PreviousOwner, DarknessFallOwner), eRealm.None);
                    BroadcastMessage(messageDFLostControl, eRealm.None);
                    BroadcastMessage(messageDFGetControl, eRealm.None);
                }
            }
        }

        private static string GetDarknessFallsOwnershipMessage(eRealm previousOwner, eRealm newOwner)
        {
            string newOwnerName = GlobalConstants.RealmToName(newOwner);

            if (previousOwner == eRealm.None)
                return $"The seals beneath the frontier flare with a baleful light. Darkness Falls now answers to {newOwnerName}.";

            string previousOwnerName = GlobalConstants.RealmToName(previousOwner);
            return $"A shudder rolls through the earth as the wards of Darkness Falls break from {previousOwnerName}'s grasp and bend to {newOwnerName}.";
        }

        public static void BroadcastMessage(string message, eRealm realm)
        {
            foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRealm(realm))
                player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            if (DiscordClientManager.TryGetClient(WebhookType.RvR, out var discordClient))
            {
                // Create your DiscordMessage with all parameters of your message.
                var discordMessage = new DiscordMessage(
                    "",
                    username: "RvR",
                    avatarUrl: "",
                    tts: false,
                    embeds: new[]
                    {
                        new DiscordMessageEmbed(
                            author: new DiscordMessageEmbedAuthor("Darkness Falls"),
                            color: 0,
                            description: message
                        )
                    }
                );

                discordClient.SendToDiscordAsync(discordMessage);
            }
        }

        public static void SetDFOwner(GamePlayer p, eRealm NewDFOwner)
        {
            if (DarknessFallOwner != NewDFOwner)
            {
                eRealm previousOwner = DarknessFallOwner;

                foreach (GamePlayer otherPlayer in ClientService.Instance.GetPlayersOfRegion(WorldMgr.GetRegion(249)))
                {
                    if (otherPlayer.Realm == DarknessFallOwner)
                        otherPlayer.Out.SendSoundEffect(217, 0, 0, 0, 0, 0);
                    else if (otherPlayer.Realm == NewDFOwner)
                        otherPlayer.Out.SendSoundEffect(216, 0, 0, 0, 0, 0);
                }

                DarknessFallOwner = NewDFOwner;
                BroadcastMessage(GetDarknessFallsOwnershipMessage(previousOwner, DarknessFallOwner), eRealm.None);
                p.Out.SendMessage(string.Format("New DF Owner set to {0}", GlobalConstants.RealmToName(NewDFOwner)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
                p.Out.SendMessage(string.Format("DF Owner is already set to {0}", GlobalConstants.RealmToName(NewDFOwner)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
        
        public override string DisplayMessage => string.Empty;
        public override int RespawnInterval { get => 11; set => base.RespawnInterval = value; }
        public override void OnEnterArea(BTPlayer player)
        {
            if (player.InCombat)
            {
                
               // player.Out.SendMessage($"Your realm does not own enough keeps.{alternative}", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
                return;
            }
            eRealm realm;
             
            if (!IsAllowedToJump(this, player))
            {
                string alternative = "";
                if (player.Level >= 10 && player.Level <= 35)
                {
                    alternative = player.Level >= 10 && player.Level <= 35 && GameServer.KeepManager.ThidrankiCK?.Realm == player.Realm ? "\nHowever, your realm owns Thidranki CK, a portal on top of the keep will zone you to Thidranki!" : "";
                }
                player.Out.SendMessage($"This portal is too magical for a realm with such a lowly number of keeps owned.{alternative}", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
                return;
            }
            base.OnEnterArea(player);
        }
        public static string RealmToName(eRealm realm)
        {
            switch (realm)
            {
                case eRealm.None: return "None";
                case eRealm.Albion: return "Albion";
                case eRealm.Midgard: return "Midgard";
                case eRealm.Hibernia: return "Hibernia";
                case eRealm.Door: return "Door";
                default: return string.Empty;
            }
        }
        public static eRealm GetOwnerRealm()
        {
            return BTCache.GetOrUpdate($"DF_OWNER_REALM", () =>
            {
                int albcount = GameServer.KeepManager.GetKeepCountByRealm(eRealm.Albion);
                int midcount = GameServer.KeepManager.GetKeepCountByRealm(eRealm.Midgard);
                int hibcount = GameServer.KeepManager.GetKeepCountByRealm(eRealm.Hibernia);

                if (albcount > midcount && albcount > hibcount)
                {
                    return eRealm.Albion;
                }
                if (midcount > albcount && midcount > hibcount)
                {
                    return eRealm.Midgard;
                }
                if (hibcount > midcount && hibcount > albcount)
                {
                    return eRealm.Hibernia;
                }
                return eRealm.None;
            }, 60);
        }
        public bool IsAllowedToJump(NPCArea_ZonePoint_DF targetPoint, GamePlayer player)
        {
            if (DOL.GS.ServerProperties.Properties.ALLOW_ALL_REALMS_DF)
                return true;
            if (player.Realm == PreviousOwner && LastRealmSwapTick + GracePeriod >= GameLoop.GameLoopTime)
                return true;
            return player.Realm == DarknessFallOwner;
        }
    }

    [Cmd("&dfkeeps", ePrivLevel.GM,
        "Debug Darkness Falls keep ownership calculation (counts + applicable keeps).",
        "&dfkeeps",
        "&dfkeeps refresh",
        "&dfkeeps list",
        "&dfkeeps list refresh")]
    public class DFKeepsCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const string CacheKey = "DF_OWNER_REALM";

        public void OnCommand(GameClient client, string[] args)
        {
            var player = client?.Player;
            if (player == null)
                return;

            bool list = args.Any(a => a.Equals("list", StringComparison.OrdinalIgnoreCase));
            bool refresh = args.Any(a => a.Equals("refresh", StringComparison.OrdinalIgnoreCase));

            if (refresh)
            {
                BTCache.Remove(CacheKey);
                NPCArea_ZonePoint_DF.CheckDFOwner();
            }

            int alb = GameServer.KeepManager.GetKeepCountByRealm(eRealm.Albion, true);
            int mid = GameServer.KeepManager.GetKeepCountByRealm(eRealm.Midgard, true);
            int hib = GameServer.KeepManager.GetKeepCountByRealm(eRealm.Hibernia, true);                                                                                                                                                                                      
            eRealm computedOwner =
                (alb > mid && alb > hib) ? eRealm.Albion :
                (mid > alb && mid > hib) ? eRealm.Midgard :
                (hib > alb && hib > mid) ? eRealm.Hibernia :
                eRealm.None;

            eRealm cachedOwner = BTCache.Get<eRealm>(CacheKey);

            DisplayMessage(client, $"DF keeps: Alb={alb}, Mid={mid}, Hib={hib}");
            DisplayMessage(client, $"DF owner: computed={computedOwner}, cached={cachedOwner} (cacheKey={CacheKey})");

            if (!list)
                return;

            var keepManager = GameServer.KeepManager as DefaultKeepManager;
            if (keepManager == null)
            {
                DisplayMessage(client, "KeepManager is not the concrete `KeepManager` type; cannot enumerate keep list here.");
                return;
            }

            var lines = new List<string>(512)
            {
                "Legend:",
                "  INCLUDED: counted by GetKeepCountByRealm",
                "  EXCLUDED: filtered out (reason shown)",
                ""
            };

            var keeps = keepManager.GetAllKeeps()
                .OrderBy(k => k.Region)
                .ThenBy(k => k.CurrentZone?.ID ?? 0)
                .ThenBy(k => k.Name ?? string.Empty)
                .ToList();

            foreach (var keep in keeps)
            {
                string reason = GetExclusionReason(keep);
                string tag = reason == null ? "INCLUDED" : "EXCLUDED";
                string realm = keep.Realm.ToString();
                int region = keep.Region;
                int currentRegionId = keep.CurrentRegion?.ID ?? 0;
                int zoneId = keep.CurrentZone?.ID ?? 0;
                string name = keep.Name ?? "(no name)";
                string keepType = keep.GetType().Name;
                bool isPortalKeep = keep.IsPortalKeep;

                lines.Add($"{tag}: [{realm}] {name} | type={keepType}"+
                          (reason == null ? "" : $" | reason={reason}"));
            }

            client.Out.SendCustomTextWindow("[ DF Keeps Debug ]", lines);
        }

        private static string GetExclusionReason(AbstractGameKeep keep)
        {
            // This mirrors KeepManager.GetKeepCountByRealm filters (KeepManager.cs lines ~566-587)
            if (keep == null)
                return "keep==null";

            // Frontier region filter is not directly accessible (m_frontierRegionsList is private),
            // so we cannot perfectly mirror it here. We still report other exclusions.
            // If a keep shows as INCLUDED here but isn't counted, it's likely failing the frontier list check.

            // Battleground check
            // KeepManager.GetKeepCountByRealm does:
            //   if (GetBattleground(keep.CurrentRegion.ID) != null || keep.Region is 250 or 251 or 252 or 253 or 165) continue;
            // We cannot call GetBattleground (protected/private), but we can mirror the region-id exclusions.
            if (keep.Region is 250 or 251 or 252 or 253 or 165)
                return $"regionExcluded({keep.Region})";

            if (keep is not GameKeep)
                return "not GameKeep";

            if (keep.IsPortalKeep)
                return "IsPortalKeep";

            string name = keep.Name ?? string.Empty;
            if (name.Contains("dagda", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("lamfotha", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("grallarhorn", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("mjollner", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("myrddin", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("excalibur", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("portal", StringComparison.OrdinalIgnoreCase))
            {
                return "nameFiltered";
            }

            return null;
        }
    }
}
