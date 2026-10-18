using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace Blackthorn.GS
{
    public class NPCArea_ZonePoint : NPCArea
    {
        public static List<NPCArea_ZonePoint> AllZonePoints = new List<NPCArea_ZonePoint>();
        public override string DisplayMessage => string.Empty;

        public List<ZonePointTarget> jumpToNPCs = null;


        public override bool AddToWorld()
        {
            Flags = GameNPC.eFlags.INVISIBLETOPLAYERS |
                    GameNPC.eFlags.CANTTARGET |
                    GameNPC.eFlags.PEACE;  //overwrite all flags and set them to this
            if (!AllZonePoints.Contains(this))
            {
                AllZonePoints.Add(this);
            }
            return base.AddToWorld();
        }
        public override int RespawnInterval { get => 11; set => base.RespawnInterval = value; }

        public override bool Interact(GamePlayer player)
        {
            if (player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
            {
                SayTo(player, $"Do you want to [relink] the target this point will jump players to?");
            }
            return base.Interact(player);
        }
        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (source is GamePlayer player && player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM && text == "relink")
            {
                RelinkJumpTo();
                SayTo(player, $"Linked {jumpToNPCs.Count} targets");
            }
            return base.WhisperReceive(source, text);
        }
        public override void OnEnterArea(BTPlayer player)
        {
            base.OnEnterArea(player);

            if (jumpToNPCs == null || jumpToNPCs.Count == 0)
            {
                RelinkJumpTo();
            }
            jumpToNPCs.Shuffle();

            // A Shrouded Isles portal takes a player with a time trial waiting into the trial.
            if (LeadsToShroudedIsles && TimeTrialService.Instance.TryEnterThroughPortal(player))
                return;

            var jumpToNPC = jumpToNPCs.FirstOrDefault(a => a.Realm == player.Realm || a.Realm == eRealm.None);
            if (jumpToNPC == null)
            {
                jumpToNPC = jumpToNPCs.FirstOrDefault();
            }
            if (jumpToNPC != null)
            {
                Zone targetZone = jumpToNPC.CurrentZone ?? WorldMgr.GetRegion(jumpToNPC.CurrentRegionID)?.GetZone(jumpToNPC.X, jumpToNPC.Y);
                if (!HomelandProtection.CheckAccess(player, targetZone, moveToBind: false))
                    return;

                // Check the client patch gate before allowing entry to an RvR zone.
                if (targetZone != null && targetZone.IsRvR && !RealmSwitchingTimer.HasMinimumBtClientRvrVersion(player))
                {
                    RealmSwitchingTimer.SendBtClientVersionDeniedMessage(player);
                    return;
                }

                // Check realm switching timer if enabled and if target zone is RvR
                if (Properties.REALM_SWITCHING_ENABLED)
                {
                    // Check if target is RvR zone and player cannot access it
                    if (targetZone != null && targetZone.IsRvR && !RealmSwitchingTimer.CanAccessRvR(player))
                    {
                        double timeLeft = RealmSwitchingTimer.GetTimeLeftOnTimer(player);
                        string message = string.Format(Properties.REALM_SWITCH_RVR_DENIED_MESSAGE, Math.Ceiling(timeLeft));

                        player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        player.Out.SendMessage("You cannot enter this RvR zone due to realm switching restrictions.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    
                        if (Properties.LOG_REALM_SWITCHING)
                        {
                            log.Info($"Player {player.Name} denied access to RvR zone via zonepoint due to realm switching timer");
                        }

                        return; // Don't teleport the player
                    }
                }

                // Proceed with normal teleportation
                player.MoveTo(jumpToNPC.CurrentRegionID, jumpToNPC.X, jumpToNPC.Y, jumpToNPC.Z, jumpToNPC.Heading);
            } else
            {
            }

        }


        private static readonly ushort[] ShroudedIslesRegions = { 51, 151, 181 }; // Avalon, Aegir's Landing, Domnann

        public bool LeadsToShroudedIsles => jumpToNPCs != null
            && jumpToNPCs.Any(target => Array.IndexOf(ShroudedIslesRegions, target.CurrentRegionID) >= 0);

        public void RelinkJumpTo()
        {
            //first find realmspecific 
            jumpToNPCs = WorldMgr.GetNPCsByName($"target:{this.Name}").Where(a => a is ZonePointTarget).Select(npc => npc as ZonePointTarget).ToList();
            foreach (var target in jumpToNPCs)
            {
                target.ZonePoint = this;
            }
            
        }

        public override ushort Model { get => 1438; set => base.Model = value; }
    }
    public class ZonePointTarget : GameNPC
    {
        public NPCArea_ZonePoint ZonePoint
        {
            get;
            set;
        }
        public override bool AddToWorld()
        { 
            Flags = GameNPC.eFlags.INVISIBLETOPLAYERS |
                    GameNPC.eFlags.CANTTARGET |
                    GameNPC.eFlags.PEACE; //overwrite all flags and set them to this
            return base.AddToWorld();
        }
        public override bool IsAttackable => false;

        public override int RespawnInterval { get => 11; set => base.RespawnInterval = value; }
    }
}
