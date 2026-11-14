using DOL.GS.PacketHandler;
using System;

namespace DOL.GS
{
    /// <summary>
    /// Supplies lying on the ground: a pile spawned around a siege, a salvaged friendly siege engine,
    /// or the wreck of an enemy one. Anyone of any realm can take from it; it empties as people do
    /// and disappears once empty or when <see cref="ExpiresAt"/> passes.
    /// </summary>
    public class GameSupplyPile : GameStaticItem
    {
        public const ushort PileModel = 3849;

        public int Supplies { get; set; }

        /// <summary>Whether what it holds is battlefield supplies (delivery credit) or plain supplies.</summary>
        public bool Fresh { get; set; }

        public int KeepID { get; set; }

        /// <summary>When the pile vanishes on its own; DateTime.MaxValue while its siege is still going.</summary>
        public DateTime ExpiresAt { get; set; } = DateTime.MaxValue;

        public GameSupplyPile()
        {
            Model = PileModel;
            Realm = eRealm.None;
        }

        public void UpdateName()
        {
            Name = Fresh ? $"battlefield supplies ({Supplies})" : $"supplies ({Supplies})";
        }

        public override bool AddToWorld()
        {
            UpdateName();
            return base.AddToWorld();
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            if (!player.IsAlive)
                return false;

            if (!player.IsWithinRadius(this, WorldMgr.INTERACT_DISTANCE))
            {
                player.Out.SendMessage("You are too far away to gather these supplies.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            int given;

            lock (this)
            {
                if (Supplies <= 0 || ObjectState != eObjectState.Active)
                    return false;

                given = SupplyStore.Give(player, Supplies, Fresh);
                Supplies -= given;
            }

            if (given <= 0)
            {
                player.Out.SendMessage("You cannot carry any more supplies.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return true;
            }

            string kind = Fresh ? "battlefield supplies" : "supplies";
            player.Out.SendMessage(Supplies > 0
                ? $"You gather {given} {kind}. {Supplies} are left in the pile."
                : $"You gather the last {given} {kind}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (Supplies <= 0)
            {
                Delete();
                return true;
            }

            UpdateName();

            foreach (GamePlayer nearby in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                ClientService.UpdateObjectForPlayer(nearby, this);

            return true;
        }

        public override void Delete()
        {
            base.Delete();
            SiegeSupplyPileService.Forget(this);
        }
    }
}
