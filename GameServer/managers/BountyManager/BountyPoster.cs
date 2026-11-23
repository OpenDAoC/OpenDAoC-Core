namespace DOL.GS;

public class BountyPoster
{
    public eRealm BountyRealm;
    public GamePlayer Ganked;
    public GamePlayer Target;
    public long RewardCopper;
    public Zone LastSeenZone;
    public long PostedTime;

    public BountyPoster(GamePlayer ganked, GamePlayer target, int reward)
    {
        BountyRealm = ganked.Realm;
        Ganked = ganked;
        Target = target;
        LastSeenZone = target.CurrentZone;
        RewardCopper = (long)reward * 10_000;
        PostedTime = GameLoop.GameLoopTime;
    }
    
    public void AddReward(int contributionValue)
    {
        RewardCopper += (long)contributionValue * 10_000;
    }
    
}