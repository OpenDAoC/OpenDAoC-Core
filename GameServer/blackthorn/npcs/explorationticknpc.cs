using System;
using System.Collections;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS;

public class ExploratonAreaControllerNPC : ExplorationAreaControllerNPC
{

}
public class ExplorationAreaControllerNPC : GameNPC
{
    ExplorationArea area = null;
    public override bool AddToWorld()
    {
        bool added = base.AddToWorld();

        AddArea();


        return added;
    }
    public override bool IsVisibleTo(GameObject checkObject)
    {
        if (checkObject is GamePlayer)
        {
            GamePlayer check = (GamePlayer)checkObject;
            return check.Client.Account.PrivLevel >= (uint)ePrivLevel.GM;
        }
        return base.IsVisibleTo(checkObject);
    }

    public override int X
    {
        get
        {
            return m_x;
        }
        set
        {
            m_x = value;
            AddArea();
        }
    }

    public override IList GetExamineMessages(GamePlayer player)
    {
        var defau = base.GetExamineMessages(player);
        StandardMobBrain brain = this.Brain as StandardMobBrain;
        if (area != null && brain.AggroRange != area.Radius)
        {
            defau.Add($"Updated area radius to {brain.AggroRange} from {area.Radius}");
            area.Radius = brain.AggroRange;
        }
        defau.Add($"This Exploration area has a range of {brain.AggroRange}");
        return defau;
    }
    public void AddArea()
    {
        if (this.CurrentRegion == null) return;
        if (area != null)
        {

            this.CurrentRegion.RemoveArea(area);
            area = null;
        }

        StandardMobBrain brain = this.Brain as StandardMobBrain;


        var region = WorldMgr.GetRegion(this.CurrentRegionID);
        area = new ExplorationArea(this.Name, this.X, this.Y, this.Z, brain.AggroRange);
        area.controller = this;
        area.CanBroadcast = true;
        area.DisplayMessage = true;
        region.AddArea(area);
    }
    public override bool RemoveFromWorld()
    {
        if (area != null)
        {
            this.CurrentRegion.RemoveArea(area);
            area = null;

        }
        return base.RemoveFromWorld();
    }
}