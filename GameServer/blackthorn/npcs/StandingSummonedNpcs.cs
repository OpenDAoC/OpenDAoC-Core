using System;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// A service NPC called into the field by the realm standing Summon NPC bonus. It stands for a
    /// few minutes, answers only the realm that summoned it, and is never anybody's enemy.
    /// </summary>
    public interface IStandingSummonedNpc
    {
        /// <summary>The realm of the player who summoned it. Only that realm may use it.</summary>
        eRealm SummonerRealm { get; set; }
    }

    /// <summary>
    /// The behaviour the three summoned services share. They descend from three different NPC base
    /// classes, so what is common to them lives here rather than in a common base.
    /// </summary>
    public static class StandingSummonedNpc
    {
        /// <summary>How long a summoned service stands when the spell names no duration of its own.</summary>
        public const int DefaultLifetimeMilliseconds = 300000;

        /// <summary>
        /// The merchant list a summoned merchant carries: an existing but empty one. A null trade
        /// list opens no merchant window at all, which would leave the player no way to sell into it,
        /// so the row set is deliberately empty rather than absent.
        /// </summary>
        public const string EmptyMerchantListId = "StandingSummonEmpty";

        private static readonly Lazy<MerchantTradeItems> _emptyTradeItems = new(() => new MerchantTradeItems(EmptyMerchantListId));

        public static MerchantTradeItems EmptyTradeItems => _emptyTradeItems.Value;

        /// <summary>
        /// Whether this player may use the summoned NPC. Enemies can see it standing there and get
        /// nothing out of it.
        /// </summary>
        public static bool CanServe(GameNPC npc, IStandingSummonedNpc summoned, GamePlayer player)
        {
            if (player == null)
                return false;

            if (player.Realm == summoned.SummonerRealm)
                return true;

            player.Out.SendMessage($"{npc.GetName(0, true)} does not answer to you.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return false;
        }

        /// <summary>Starts the countdown that removes the NPC again.</summary>
        public static void StartLifetime(GameNPC npc, int durationMilliseconds)
        {
            _ = new ECSGameTimer(npc, OnLifetimeExpired, durationMilliseconds > 0 ? durationMilliseconds : DefaultLifetimeMilliseconds);
        }

        private static int OnLifetimeExpired(ECSGameTimer timer)
        {
            (timer.Owner as GameNPC)?.Delete();
            return 0;
        }
    }

    /// <summary>Buys what the summoner's realm brings it and sells nothing.</summary>
    public class StandingSummonedMerchant : GameMerchant, IStandingSummonedNpc
    {
        public eRealm SummonerRealm { get; set; }

        public override bool AddToWorld()
        {
            TradeItems = StandingSummonedNpc.EmptyTradeItems;
            return base.AddToWorld();
        }

        public override bool Interact(GamePlayer player)
        {
            return StandingSummonedNpc.CanServe(this, this, player) && base.Interact(player);
        }

        public override bool WhisperReceive(GameLiving source, string str)
        {
            return StandingSummonedNpc.CanServe(this, this, source as GamePlayer) && base.WhisperReceive(source, str);
        }

        public override void OnPlayerBuy(GamePlayer player, int item_slot, int number)
        {
            if (!StandingSummonedNpc.CanServe(this, this, player))
                return;

            base.OnPlayerBuy(player, item_slot, number);
        }

        public override void OnPlayerSell(GamePlayer player, DbInventoryItem item)
        {
            if (!StandingSummonedNpc.CanServe(this, this, player))
                return;

            base.OnPlayerSell(player, item);
        }
    }

    /// <summary>Opens the character vault for the summoner's realm.</summary>
    public class StandingSummonedVaultKeeper : GameVaultKeeper, IStandingSummonedNpc
    {
        public eRealm SummonerRealm { get; set; }

        public override bool Interact(GamePlayer player)
        {
            return StandingSummonedNpc.CanServe(this, this, player) && base.Interact(player);
        }
    }

    /// <summary>Opens the account vault for the summoner's realm.</summary>
    public class StandingSummonedAccountVaultKeeper : AccountVaultKeeper, IStandingSummonedNpc
    {
        public eRealm SummonerRealm { get; set; }

        public override bool Interact(GamePlayer player)
        {
            return StandingSummonedNpc.CanServe(this, this, player) && base.Interact(player);
        }

        public override bool WhisperReceive(GameLiving source, string text)
        {
            return StandingSummonedNpc.CanServe(this, this, source as GamePlayer) && base.WhisperReceive(source, text);
        }
    }
}
