using System;
using Blackthorn.GS;
using DOL.Events;
using DOL.GS.PacketHandler;

namespace DOL.GS;

/// <summary>
/// The Time Trials Portal: an invisible area on a portal that takes a group member whose
/// trial is waiting into it. The client's own zone jumps are ignored by this server, so a
/// portal the client draws does nothing unless an area like this stands on it.
/// </summary>
public class TimeTrialPortal : NPCArea
{
    private const int Radius = 250;

    [GameServerStartedEvent]
    public static void SpawnPortals(DOLEvent e, object sender, EventArgs args)
    {
        if (!TimeTrialGuideNPC.SpawnInWorld || !TimeTrialService.Instance.HasEnabledDefinitions())
            return;

        // Midgard: the portal in Gotar beside the Shrouded Isles landing (/loc in the portal).
        SpawnPortal(240, 771502, 835902, 4706);
        // Hibernia: the portal ring in Shannon Estuary.
        SpawnPortal(241, 309882, 644834, 4880);
        // Albion's portal is an NPCArea_ZonePoint, which hands waiting players over itself.
    }

    private static void SpawnPortal(ushort regionId, int x, int y, int z)
    {
        Region region = WorldMgr.GetRegion(regionId);
        if (region == null) return;

        TimeTrialPortal portal = new()
        {
            Name = "Time Trials Portal",
            CurrentRegion = region,
            X = x,
            Y = y,
            Z = z,
            Level = 1,
            MaxSpeedBase = 0
        };
        portal.SetOwnBrain(new NPCAreaBrain { AggroRange = Radius });
        portal.AddToWorld();
    }

    public override bool AddToWorld()
    {
        Flags = eFlags.INVISIBLETOPLAYERS | eFlags.CANTTARGET | eFlags.PEACE;
        return base.AddToWorld();
    }

    public override string DisplayMessage => string.Empty;

    public override void OnEnterArea(BTPlayer player)
    {
        base.OnEnterArea(player);
        if (!TimeTrialService.Instance.TryEnterThroughPortal(player))
            player.Out.SendMessage("This is the Time Trials Portal. Speak to a Time Trial Guide to begin a trial, then return here.",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
    }
}
