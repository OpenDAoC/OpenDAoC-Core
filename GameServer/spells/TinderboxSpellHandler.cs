using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Database;

namespace DOL.GS.Spells
{
    [SpellHandler(eSpellType.Tinderbox)]
    public class TinderboxSpellHandler : SpellHandler
    {
        public const ushort DefaultCampfirePlacementRadius = 1000;
        public const ushort DungeonCampfirePlacementRadius = 500;
        public const int KeepCampfireExclusionRadius = 6000;

        public TinderboxSpellHandler(GameLiving caster, Spell spell, SpellLine spellLine) : base(caster, spell, spellLine)
        {
        }

        public override bool CheckBeginCast(GameLiving selectedTarget)
        {
            if (Caster is not GamePlayer player)
                return false;

            if (player.CurrentRegion == null)
            {
                player.Out.SendMessage("You cannot use that here.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            return ValidateCampfirePlacement(player, true) && base.CheckBeginCast(player);
        }

        public override void ApplyEffectOnTarget(GameLiving target)
        {
            if (Caster is not GamePlayer player)
                return;

            if (!ValidateCampfirePlacement(player, true))
                return;

            CampfireWorldObject campfire = new()
            {
                X = player.X,
                Y = player.Y,
                Z = player.Z,
                Heading = player.Heading,
                CurrentRegionID = player.CurrentRegionID,
                LifetimeMilliseconds = GetCampfireLifetimeMilliseconds(player),
                Realm = player.Realm,
            };

            if (player.CurrentHouse != null)
            {
                campfire.CurrentHouse = player.CurrentHouse;
                campfire.InHouse = true;
            }

            if (!campfire.AddToWorld())
            {
                player.Out.SendMessage("The campfire fizzles and fails to catch.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            SendEffectAnimation(player, 0, false, 1);
            player.Out.SendMessage("You place a campfire at your feet.", eChatType.CT_Items, eChatLoc.CL_SystemWindow);
        }

        public override bool StartSpell(GameLiving target, DbInventoryItem item)
        {
            if (!CheckBeginCast(target))
                return false;

            return base.StartSpell(target, item);
        }

        /// <summary>
        /// How long the placed campfire burns. Realm standing adds whole minutes on top of the
        /// server property, so a rank 7 pick is worth five more minutes and a rank 8 holder six.
        /// </summary>
        private static uint GetCampfireLifetimeMilliseconds(GamePlayer player)
        {
            int lifetimeMinutes = Properties.CAMPFIRE_DURATION_MINUTES;

            if (lifetimeMinutes <= 0)
                lifetimeMinutes = 1;

            if (RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.TinderboxDuration, value: out double extraMinutes))
                lifetimeMinutes += (int) extraMinutes;

            long milliseconds = lifetimeMinutes * 60_000L;
            return milliseconds > uint.MaxValue ? uint.MaxValue : (uint)milliseconds;
        }

        private static bool ValidateCampfirePlacement(GamePlayer player, bool sendMessage)
        {
            if (GameServer.KeepManager.GetClosestKeepToSpot(
                    player.CurrentRegionID,
                    player.X,
                    player.Y,
                    player.Z,
                    KeepCampfireExclusionRadius) != null)
            {
                if (sendMessage)
                {
                    player.Out.SendMessage(
                        "You cannot place a Tinderbox within 6000 units of a keep.",
                        eChatType.CT_System,
                        eChatLoc.CL_SystemWindow);
                }

                return false;
            }

            ushort radius = GetCampfirePlacementRadius(player);
            bool hasNearbyFriendlyCampfire = CampfireWorldObject.HasFriendlyCampfireNearby(player, radius);

            if (!hasNearbyFriendlyCampfire)
                return true;

            if (sendMessage)
            {
                player.Out.SendMessage(
                    $"You cannot place a Tinderbox so close to another one.",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
            }

            return false;
        }

        public static ushort GetCampfirePlacementRadius(GameObject source)
        {
            if (source.CurrentZone?.IsDungeon == true || source.CurrentRegion?.IsDungeon == true)
                return DungeonCampfirePlacementRadius;

            return DefaultCampfirePlacementRadius;
        }

        public static ushort GetCampfirePlacementRadius(GamePlayer player)
        {
            return GetCampfirePlacementRadius((GameObject)player);
        }
    }
}
