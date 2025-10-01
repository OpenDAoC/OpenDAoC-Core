using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.Scripts;
using DOL.GS.Spells;

namespace DOL.GS
{
	/// <summary>
	/// Hibernia teleporter.
	/// </summary>
	/// <author>Aredhel</author>
	public class HiberniaTeleporter : GameNPC
	{
		// Static unlock system reference (read-only access to UnlockTeleporter system)
		private static readonly ConcurrentDictionary<string, HashSet<UnlockTeleporter>> unLock = 
			typeof(UnlockTeleporter).GetField("unLock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
				?.GetValue(null) as ConcurrentDictionary<string, HashSet<UnlockTeleporter>> ?? new ConcurrentDictionary<string, HashSet<UnlockTeleporter>>();

		// Free teleport locations (always available)
		private readonly List<string> _freeHiberniaLocations = new List<string>
		{
			"Druim Ligen", "Druim Cain", "Tir na Nog", "Shannon Estuary"
		};

		// Unlockable teleport locations (read from UnlockTeleporter system)
		private readonly List<string> _unlockableHiberniaLocations = new List<string>
		{
			"Mag Mell", "Ardee", "Howth", "Connla",
			"Mardagh", "Ardagh", "Tir na mBeo", "Basar",
			"Brynach", "Cursed Forest Encampment", "Innis Carthaig", "Culraid", "Tir Urphost",
			"Siopa"
		};

		/// <summary>
		/// The type of teleporter; this is used in order to be able to handle
		/// identical TeleportIDs differently, depending on the actual teleporter.
		/// </summary>
		protected virtual String Type
		{
			get { return String.Empty; }
		}

		/// <summary>
		/// The destination realm. 
		/// </summary>
		protected virtual eRealm DestinationRealm
		{
			get { return Realm; }
		}

		/// <summary>
		/// Display the teleport indicator around this teleporters feet
		/// </summary>
		public override bool ShowTeleporterIndicator
		{
			get { return true; }
		}

		/// <summary>
		/// Checks if a location is unlocked for the player (reads from UnlockTeleporter system)
		/// </summary>
		private bool IsLocationUnlocked(GamePlayer player, string location)
		{
			// If unlock system is disabled, all locations are available based on level
			if (!ServerProperties.Properties.ENABLE_UNLOCK_TELEPORTER)
			{
				return IsLocationUnlockedByLevel(player, location);
			}

			// Check if location is actually unlocked via the UnlockTeleporter system
			if (unLock.TryGetValue(location, out var teleporters))
			{
				if (player is BTPlayer btPlayer)
				{
					return teleporters.Any(npc => btPlayer.ExploreList.Contains(npc.InternalID));
				}
			}

			return false;
		}

		/// <summary>
		/// Level-based unlock system (fallback when unlock system is disabled)
		/// </summary>
		private bool IsLocationUnlockedByLevel(GamePlayer player, string location)
		{
			switch (location.ToLower())
			{
				// Hibernia - Level 1 locations
				case "mag mell":
				case "ardee":
				case "howth":
				case "connla":
					return player.Level >= 1;
				
				// Hibernia - Level 10 locations
				case "mardagh":
				case "ardagh":
				case "tir na mbeo":
				case "basar":
					return player.Level >= 10;
				
				// Hibernia - Level 20 locations
				case "brynach":
				case "cursed forest encampment":
				case "innis carthaig":
				case "culraid":
				case "tir urphost":
					return player.Level >= 20;
				
				// Hibernia - Level 25 locations
				case "siopa":
					return player.Level >= 25;
				
				default:
					return true;
			}
		}

		/// <summary>
		/// Gets the list of unlocked locations for display (READ-ONLY, no unlocking)
		/// </summary>
		private List<string> GetUnlockedLocations(GamePlayer player)
		{
			var result = new List<string>(_freeHiberniaLocations);
			result.AddRange(_unlockableHiberniaLocations.Where(loc => IsLocationUnlocked(player, loc)));
			result.Add("Housing");
			
			return result;
		}

		/// <summary>
		/// Player right-clicked the teleporter.
		/// </summary>
		/// <param name="player"></param>
		/// <returns></returns>
		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player) || GameRelic.IsPlayerCarryingRelic(player)) return false;

			if (player.Realm != eRealm.Hibernia && player.Client.Account.PrivLevel == 1) return false;

			TurnTo(player, 10000);

			// NO UNLOCKING HERE - only display available locations
			var unlockedLocations = GetUnlockedLocations(player);
			var message = "Greetings, " + player.Name +
			              " I am able to channel energy to transport you to distant lands.\n\n" +
			              "[Druim Ligen] in Connacht\n" +
			              "[Druim Cain] in Bri Leith\n" +
			              "[Shannon Estuary] watchtower\n" +
			              "[Tir na Nog] our glorious capital\n\n" +
			              "[Housing]\n\n";

			if (unlockedLocations.Count > 5)
			{
				message += "Unlocked Ports:\n";
				var unlocked = unlockedLocations.Except(_freeHiberniaLocations).Except(new[] { "Housing" });
				message += string.Join("\n", unlocked.Select(loc => $"[{loc}]"));
			}

			SayTo(player, message);
			return true;
		}

		public override bool WhisperReceive(GameLiving source, string str)
		{
			if (!base.WhisperReceive(source, str)) return false;

			GamePlayer player = source as GamePlayer;
			if (player == null)
				return false;

			if (GameRelic.IsPlayerCarryingRelic(player))
				return false;

			return GetTeleportLocation(player, str);
		}

        protected virtual bool GetTeleportLocation(GamePlayer player, string text)
        {
            // Check if the player has access to this location (READ-ONLY check)
            var unlockedLocations = GetUnlockedLocations(player);
            bool hasAccess = unlockedLocations.Any(loc => loc.ToLower().Contains(text.ToLower())) ||
                           text.ToLower() == "housing" || text.ToLower() == "entrance" ||
                           text.ToLower() == "personal" || text.ToLower() == "guild" || text.ToLower() == "hearth";

            if (!hasAccess)
            {
                if (ServerProperties.Properties.ENABLE_UNLOCK_TELEPORTER)
                {
                    SayTo(player, "I'm sorry, but you haven't unlocked that teleport location yet. You need to visit that location first to unlock it!");
                }
                else
                {
                    SayTo(player, "I'm sorry, but you haven't unlocked that teleport location yet. Reach a higher level to unlock additional destinations!");
                }
                return false;
            }

            if (text.ToLower() == "housing")
            {
                SayTo(player,
                    "I can send you to your [personal] or [guild] house. If you do not have a personal house, I can teleport you to the housing [entrance] or your housing [hearth] bindstone.");
                return false;
            }

            // Another special case is personal house, as there is no location
            // that will work for every player.
            if (text == "Entrance") text = text.ToLower();

            if (text.ToLower() == "personal")
            {
                House house = HouseMgr.GetHouseByPlayer(player);

                if (house == null)
                {
                    text = "entrance"; // Fall through, port to housing entrance.
                }
                else
                {
                    IGameLocation location = house.OutdoorJumpPoint;
                    DbTeleport teleport = new DbTeleport();
                    teleport.TeleportID = "your house";
                    teleport.Realm = (int)DestinationRealm;
                    teleport.RegionID = location.RegionID;
                    teleport.X = location.X;
                    teleport.Y = location.Y;
                    teleport.Z = location.Z;
                    teleport.Heading = location.Heading;
                    OnDestinationPicked(player, teleport);
                    return true;
                }
            }

            // Yet another special case the port to the 'hearth' what means
            // that the player will be ported to the defined house bindstone
            if (text.ToLower() == "hearth")
            {
                // Check if player has set a house bind
                if (!(player.BindHouseRegion > 0))
                {
                    SayTo(player, "Sorry, you haven't set any house bind point yet.");
                    return false;
                }

                // Check if the house at the player's house bind location still exists
                ArrayList houses = (ArrayList)HouseMgr.GetHousesCloseToSpot((ushort)player.BindHouseRegion,
                    player.BindHouseXpos, player.BindHouseYpos, 700);
                if (houses.Count == 0)
                {
                    SayTo(player, "I'm afraid I can't teleport you to your hearth since the house at your " +
                                  "house bind location has been torn down.");
                    return false;
                }

                // Check if the house at the player's house bind location contains a bind stone
                House targetHouse = (House)houses[0];
                IDictionary<uint, DbHouseHookPointItem> hookpointItems = targetHouse.HousepointItems;
                Boolean hasBindstone = false;

                foreach (KeyValuePair<uint, DbHouseHookPointItem> targetHouseItem in hookpointItems)
                {
                    if (((GameObject)targetHouseItem.Value.GameObject).GetName(0, false).ToLower()
                        .EndsWith("bindstone"))
                    {
                        hasBindstone = true;
                        break;
                    }
                }

                if (!hasBindstone)
                {
                    SayTo(player, "I'm sorry to tell that the bindstone of your current house bind location " +
                                  "has been removed, so I'm not able to teleport you there.");
                    return false;
                }

                // Check if the player has the permission to bind at the house bind stone
                if (!targetHouse.CanBindInHouse(player))
                {
                    SayTo(player, "You're no longer allowed to bind at the house bindstone you've previously " +
                                  "chosen, hence I'm not allowed to teleport you there.");
                    return false;
                }

                DbTeleport teleport = new DbTeleport();
                teleport.TeleportID = "hearth";
                teleport.Realm = (int)DestinationRealm;
                teleport.RegionID = player.BindHouseRegion;
                teleport.X = player.BindHouseXpos;
                teleport.Y = player.BindHouseYpos;
                teleport.Z = player.BindHouseZpos;
                teleport.Heading = player.BindHouseHeading;
                OnDestinationPicked(player, teleport);
                return true;
            }

            if (text.ToLower() == "guild")
            {
                House house = HouseMgr.GetGuildHouseByPlayer(player);

                if (house == null)
                {
                    SayTo(player, $"I'm sorry but {player.Guild?.Name ?? "your guild"} doesn't own a Guild House.");
                    return false;
                }
                else
                {
                    IGameLocation location = house.OutdoorJumpPoint;
                    DbTeleport teleport = new DbTeleport();
                    teleport.TeleportID = "guild house";
                    teleport.Realm = (int)DestinationRealm;
                    teleport.RegionID = location.RegionID;
                    teleport.X = location.X;
                    teleport.Y = location.Y;
                    teleport.Z = location.Z;
                    teleport.Heading = location.Heading;
                    OnDestinationPicked(player, teleport);
                    return true;
                }
            }

            // Find the teleport location in the database.
            // First try with the realm-specific type
            DbTeleport port = WorldMgr.GetTeleportLocation(DestinationRealm, String.Format("{0}:{1}", Type, text));

            // If not found, try with empty type (like AllRealmsTeleporter)
            if (port == null)
            {
                port = WorldMgr.GetTeleportLocation(DestinationRealm, String.Format(":{0}", text));
            }

            if (port != null)
            {
                if (port.RegionID == 0 && port.X == 0 && port.Y == 0 && port.Z == 0)
                {
                    OnSubSelectionPicked(player, port);
                }
                else
                {
                    OnDestinationPicked(player, port);
                }

                return false;
            }

            return true; // Needs further processing.
        }

        /// <summary>
        /// Player has picked a destination.
        /// Override if you need the teleporter to say something to the player
        /// before porting him.
        /// </summary>
        /// <param name="player"></param>
        /// <param name="destination"></param>
        protected virtual void OnDestinationPicked(GamePlayer player, DbTeleport destination)
        {
            Region region = WorldMgr.GetRegion((ushort)destination.RegionID);

            if (region == null || region.IsDisabled)
            {
                player.Out.SendMessage("This destination is not available.", eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
                return;
            }

            var message = $"{Name} says, \"I'm now teleporting you to {destination.TeleportID}.\"";

            player.Out.SendMessage(message, eChatType.CT_Say, eChatLoc.CL_ChatWindow);

            OnTeleportSpell(player, destination);
        }

        /// <summary>
        /// Player has picked a subselection.
        /// Override to pass teleport options on to the player.
        /// </summary>
        /// <param name="player"></param>
        /// <param name="subSelection"></param>
        protected virtual void OnSubSelectionPicked(GamePlayer player, DbTeleport subSelection)
        {
        }

        /// <summary>
        /// Teleport the player to the designated coordinates using the
        /// portal spell.
        /// </summary>
        /// <param name="player"></param>
        /// <param name="destination"></param>
        protected virtual void OnTeleportSpell(GamePlayer player, DbTeleport destination)
		{
			SpellLine spellLine = SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells);
			List<Spell> spellList = SkillBase.GetSpellList(GlobalSpellsLines.Mob_Spells);
			Spell spell = SkillBase.GetSpellByID(5999); // UniPortal spell.

			if (spell != null)
			{
				UniPortal portalHandler = new UniPortal(this, spell, spellLine, destination);
				portalHandler.StartSpell(player);
				return;
			}

			// Spell not found in the database, fall back on default procedure.

			if (player.Client.Account.PrivLevel > 1)
				player.Out.SendMessage("Uni-Portal spell not found.",
					eChatType.CT_Skill, eChatLoc.CL_SystemWindow);

			this.OnTeleport(player, destination);
		}

		/// <summary>
		/// Teleport the player to the designated coordinates. 
		/// </summary>
		/// <param name="player"></param>
		/// <param name="destination"></param>
		protected virtual void OnTeleport(GamePlayer player, DbTeleport destination)
		{
			if (player.InCombat == false && GameRelic.IsPlayerCarryingRelic(player) == false)
			{
				player.LeaveHouse();
				GameLocation currentLocation =
					new GameLocation("TeleportStart", player.CurrentRegionID, player.X, player.Y, player.Z);
				player.MoveTo((ushort) destination.RegionID, destination.X, destination.Y, destination.Z,
					(ushort) destination.Heading);
				GameServer.ServerRules.OnPlayerTeleport(player, currentLocation, destination);
			}
		}
	}
}