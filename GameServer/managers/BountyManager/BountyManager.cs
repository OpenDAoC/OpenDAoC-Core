using System;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS;

public class BountyManager
{
    private static readonly System.Threading.Lock BountyLock = new();
    private const string KILLEDBY = "KilledBy";

    private static HybridDictionary ActiveBounties;

    private static BountyPoster m_nextPosterToExpire;

    private static int minBountyReward;
    private static int maxBountyReward;

    private static long bountyDuration = Properties.BOUNTY_DURATION * 60000; // 60000ms = 1 minute
    private static double bountyRate = Properties.BOUNTY_PAYOUT_RATE;

    [ScriptLoadedEvent]
    public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
    {
        GameEventMgr.AddHandler(GameLivingEvent.Dying, GreyPlayerKilled);
        GameEventMgr.AddHandler(GameLivingEvent.Dying, BountyKilled);
        GameEventMgr.AddHandler(GameLivingEvent.EnemyKilled, PlayerKilled);
    }

    public BountyManager()
    {
        minBountyReward = Properties.BOUNTY_MIN_REWARD;
        maxBountyReward = Properties.BOUNTY_MAX_REWARD;
        ActiveBounties = new HybridDictionary();
        ResetBounty();
    }

    public static void ResetBounty()
    {
        using var bountyScope = BountyLock.EnterScope();
        if (ActiveBounties == null)
            ActiveBounties = new HybridDictionary();
        ActiveBounties.Clear();
    }

    private static void GreyPlayerKilled(DOLEvent e, object sender, EventArgs args)
    {
        GamePlayer player = sender as GamePlayer;

        if (player == null) return;

        if (e != GameLivingEvent.Dying) return;

        DyingEventArgs eArgs = args as DyingEventArgs;

        if (eArgs?.Killer is not GamePlayer) return;

        GamePlayer killer = eArgs.Killer as GamePlayer;

        if (player.Realm == killer?.Realm) return;

        if (!(killer?.GetConLevel(player) <= -3)) return;

        player.TempProperties.SetProperty(KILLEDBY, killer);
        player.Out.SendMessage($"Use /bounty add <amount> if you want to call a bounty for {killer.Name}'s head!",
            eChatType.CT_Important, eChatLoc.CL_SystemWindow);
    }

    private static void BountyKilled(DOLEvent e, object sender, EventArgs args)
    {
        using var bountyScope = BountyLock.EnterScope();
        GamePlayer killedPlayer = sender as GamePlayer;

        if (killedPlayer == null) return;

        if (e != GameLivingEvent.Dying) return;

        DyingEventArgs eArgs = args as DyingEventArgs;

        GamePlayer killerPlayer = eArgs.Killer as GamePlayer;

        if (killerPlayer == null) return;

        if (killerPlayer.Realm == killedPlayer.Realm) return;

        var activeBounties = GetActiveBountiesForPlayer(killedPlayer);

        if (activeBounties is null || !activeBounties.Any()) return;

        foreach (BountyPoster activeBounty in activeBounties.ToList())
        {
            List<GamePlayer> playersToAward = new List<GamePlayer>();

            var gainerList = killedPlayer.XPGainers;
            foreach (var pair in gainerList)
            {
                GameLiving living = pair.Key as GameLiving;
                GamePlayer player = living as GamePlayer;
                if (player == null) continue;
                if (player.Realm == activeBounty.BountyRealm)
                {
                    playersToAward.Add(player);
                }
            }

            if (playersToAward.Count == 0)
                continue;

            long budget = BountyPayout(activeBounty.RewardCopper);
            long reward = budget / playersToAward.Count;
            RemoveBounty(activeBounty);
            foreach (GamePlayer player in playersToAward)
                player.AddMoney(EMoneySource.BountyEscrow, reward, "You have been rewarded {0} extra for killing a bounty target!");

            BroadcastBountyKill(activeBounty);
        }
    }

    private static void PlayerKilled(DOLEvent e, object sender, EventArgs args)
    {
        using var bountyScope = BountyLock.EnterScope();
        GamePlayer player = sender as GamePlayer;

        if (player == null) return;

        if (e != GameLivingEvent.EnemyKilled) return;

        EnemyKilledEventArgs eArgs = args as EnemyKilledEventArgs;

        if (eArgs?.Target is not GamePlayer) return;

        // SECONDARY QUEUE DISABLED - All contender participation now opt-in via /contender join
        // if (player.Group == null && player.effectListComponent.ContainsEffectForEffectType(eEffect.BGBolster) && player.LevelToUse == 50)
        // {
        //     ContenderService.AddPlayerToSecondaryQueue(player);
        // }

        var activeBounties = GetActiveBountiesForPlayer(player);

        if (activeBounties == null || activeBounties.Count <= 0) return;
        if (player.GetConLevel(eArgs.Target as GamePlayer) != 0) return;

        foreach (BountyPoster activeBounty in activeBounties.ToList())
        {
            long stolenReward = activeBounty.RewardCopper - BountyPayout(activeBounty.RewardCopper);
            activeBounty.RewardCopper -= stolenReward;
            player.AddMoney(EMoneySource.BountyEscrow, stolenReward, "You have stolen {0} from a bounty on you!");

            if (activeBounty.RewardCopper > (long)minBountyReward * 10_000)
                continue;

            BroadcastExpiration(activeBounty);
            RemoveBounty(activeBounty);
        }
    }

    public static bool TryPostBounty(GamePlayer killed, GamePlayer killer, int amount)
    {
        using var bountyScope = BountyLock.EnterScope();
        if (!ReferenceEquals(killed.TempProperties.GetProperty<GamePlayer>(KILLEDBY), killer)
            || amount < minBountyReward || amount > maxBountyReward)
            return false;

        ActiveBounties ??= new HybridDictionary();
        List<BountyPoster> realmBounties = ActiveBounties[killed.Realm] as List<BountyPoster>;
        BountyPoster existing = realmBounties?.Find(poster => poster.Ganked == killed);
        if (existing != null && existing.Target != killer)
            return false;

        long copper = (long)amount * 10_000;
        if (!killed.RemoveMoney(EMoneySink.Bounty, copper))
            return false;

        killed.TempProperties.RemoveProperty(KILLEDBY);
        if (existing != null)
        {
            existing.RewardCopper += copper;
            existing.LastSeenZone = killed.CurrentZone;
            existing.PostedTime = GameLoop.GameLoopTime;
            BroadcastBounty(existing);
        }
        else
        {
            if (realmBounties == null)
                ActiveBounties[killed.Realm] = realmBounties = new List<BountyPoster>();
            BountyPoster poster = new(killed, killer, amount);
            realmBounties.Add(poster);
            BroadcastBounty(poster);
        }
        return true;
    }

    private static long BountyPayout(long balance)
    {
        double rate = double.IsFinite(bountyRate) ? Math.Clamp(bountyRate, 0, 1) : 0;
        return (long)(balance * (decimal)rate);
    }

    private static void RemoveBounty(BountyPoster bountyPoster)
    {
        foreach (List<BountyPoster> bPL in ActiveBounties.Values)
        {
            foreach (BountyPoster bP in bPL)
            {
                if (bP == null) continue;
                if (bP != bountyPoster) continue;
                bPL.Remove(bP);
                return;
            }
        }
    }

    public static void CheckExpiringBounty()
    {
        using var bountyScope = BountyLock.EnterScope();
        long expireTime = 0;

        if (ActiveBounties.Count > 0)
        {
            var activeBounties = ActiveBounties.Values;
            foreach (List<BountyPoster> bPL in activeBounties)
            {
                try
                {
                    var bountyList = bPL.ToList();
                    foreach (BountyPoster bP in bountyList)
                    {
                        if (bP == null) continue;
                        if (bP.PostedTime + bountyDuration >= expireTime && expireTime != 0) continue;
                        expireTime = bP.PostedTime + bountyDuration;
                        m_nextPosterToExpire = bP;
                        if (!GameServiceUtils.ShouldTick(expireTime)) continue;

                        GamePlayer playerToReimburse = bP.Ganked;
                        long reward = BountyPayout(bP.RewardCopper);
                        RemoveBounty(bP);
                        playerToReimburse.AddMoney(EMoneySource.BountyEscrow, reward, "You have been reimbursed {0} for your expired bounty.");
                        BroadcastExpiration(bP);
                        m_nextPosterToExpire = null;
                    }
                } catch (Exception)
                {
                }
            }
        }
        else
        {
            m_nextPosterToExpire = null;
        }
    }

    private static List<BountyPoster> GetActiveBountiesForPlayer(GamePlayer player)
    {
        using var bountyScope = BountyLock.EnterScope();
        if (ActiveBounties == null || ActiveBounties.Count == 0) return null;
        List<BountyPoster> playerBounties = new();

        foreach (List<BountyPoster> bPL in ActiveBounties.Values)
        {
            foreach (BountyPoster bP in bPL)
            {
                if (bP == null) continue;
                if (bP.Target.Name != player.Name) continue;
                playerBounties.Add(bP);
            }
        }

        return playerBounties;
    }

    private static List<BountyPoster> GetAllBounties()
    {
        using var bountyScope = BountyLock.EnterScope();
        if (ActiveBounties == null || ActiveBounties.Count == 0) return null;
        List<BountyPoster> playerBounties = new();

        foreach (List<BountyPoster> bPL in ActiveBounties.Values)
        {
            foreach (BountyPoster bP in bPL)
            {
                if (bP == null) continue;
                playerBounties.Add(bP);
            }
        }

        return playerBounties;
    }

    private static BountyPoster GetActiveBountyForPlayerForRealm(eRealm realm, GamePlayer player)
    {
        using var bountyScope = BountyLock.EnterScope();
        foreach (List<BountyPoster> bPL in ActiveBounties.Values)
        {
            foreach (BountyPoster bP in bPL)
            {
                if (bP == null) continue;
                if (bP.Target.Name != player.Name) continue;
                if (bP.Ganked.Realm != realm) continue;
                return bP;
            }
        }

        return ActiveBounties[realm] as BountyPoster;
    }

    private static void BroadcastBounty(BountyPoster poster)
    {
        string message = $"{poster.Ganked.Name} is offering {Money.GetString(poster.RewardCopper)} for the head of {poster.Target.Name} in {poster.Target.CurrentZone.Description}";

        foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRealm(poster.Ganked.Realm))
        {
            player.Out.SendMessage(message, eChatType.CT_ScreenCenterSmaller, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage(message, eChatType.CT_Broadcast, eChatLoc.CL_SystemWindow);
        }

        GamePlayer killer = ClientService.Instance.GetPlayerByPartialName(poster.Target.Name, out _);

        if (killer == null)
            return;

        string messageToKiller = $"{poster.Ganked.Name} is offering {Money.GetString(poster.RewardCopper)} for your head!";
        killer.Out.SendMessage(messageToKiller, eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
        killer.Out.SendMessage($"ATTENTION!\n{messageToKiller}", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
    }

    private static void BroadcastBountyKill(BountyPoster poster)
    {
        string message = $"{poster.Target.Name} has been killed and the bounty has been paid out!";

        foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRealm(poster.Ganked.Realm))
            player.Out.SendMessage(message, eChatType.CT_Broadcast, eChatLoc.CL_SystemWindow);
    }

    private static void BroadcastExpiration(BountyPoster poster)
    {
        string message = $"{poster.Ganked.Name}'s Bounty Hunt for {poster.Target.Name}'s head has expired.";

        foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRealm(poster.Ganked.Realm))
            player.Out.SendMessage(message, eChatType.CT_ScreenCenter_And_CT_System, eChatLoc.CL_SystemWindow);

        GamePlayer killer = ClientService.Instance.GetPlayerByPartialName(poster.Target.Name, out _);

        if (killer == null)
            return;

        string messageToKiller = $"{poster.Ganked.Name}'s Bounty Hunt for your head has expired!";
        killer.Out.SendMessage(messageToKiller, eChatType.CT_ScreenCenter_And_CT_System, eChatLoc.CL_SystemWindow);
    }

    public static IList<string> GetTextList(GamePlayer player)
    {
        long timeLeft;
        List<string> temp = new List<string>();
        temp.Clear();

        var activePosters = GetActiveBountiesForPlayer(player);

        if (activePosters != null)
        {
            if (activePosters.Count > 0)
            {
                temp.Add($"ATTENTION: You have {activePosters.Count} bounties on your head!");
                temp.Add("");
        
                foreach (var bounty in activePosters)
                {
                    timeLeft = bountyDuration - (GameLoop.GameLoopTime - bounty.PostedTime);
                    temp.Add(
                        $"{GlobalConstants.RealmToName(bounty.BountyRealm)} [{Money.GetString(bounty.RewardCopper)} - {TimeSpan.FromMilliseconds(timeLeft).Minutes}m {TimeSpan.FromMilliseconds(timeLeft).Seconds}s]");
                }
        
                temp.Add("");
            }
        }

        var count = 0;
        var bountyAvailable = false;

        var allBounties = GetAllBounties();
        if (allBounties != null)
        {
            foreach (BountyPoster bounty in allBounties)
            {
                if (bounty.BountyRealm != player.Realm) continue;
                count++;
                bountyAvailable = true;
                timeLeft = bountyDuration - (GameLoop.GameLoopTime - bounty.PostedTime);
                temp.Add(
                    $"{count} - {bounty.Target.Name} the {bounty.Target.CharacterClass.Name}, last seen in {bounty.LastSeenZone.Description} [{Money.GetString(bounty.RewardCopper)} - {TimeSpan.FromMilliseconds(timeLeft).Minutes}m {TimeSpan.FromMilliseconds(timeLeft).Seconds}s]");
            }
        }
        
        if (!bountyAvailable) temp.Add("Your Realm doesn't have any Bounty Hunt posted.");

        return temp;
    }
}
