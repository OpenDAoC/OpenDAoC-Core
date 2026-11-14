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

        /// <summary>Most supplies one gather takes; another interact is needed for more.</summary>
        public const int SuppliesPerGather = 10;
        /// <summary>Gathering takes this long per supply: 10 s for a full load of 10.</summary>
        public const int MillisecondsPerSupply = 1000;
        private const int PickupAnimationMilliseconds = 2500;
        private const int GatherMoveTolerance = 120;
        private const string GatherTimerProperty = "BLACKTHORN_SUPPLY_PILE_GATHER";

        /// <summary>Whether the player is in the middle of gathering from a pile.</summary>
        public static bool IsGathering(GamePlayer player) => player?.TempProperties.GetProperty<ECSGameTimer>(GatherTimerProperty) is { IsAlive: true };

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

            if (Supplies <= 0 || ObjectState != eObjectState.Active)
                return false;

            if (IsGathering(player))
            {
                player.Out.SendMessage("You are already gathering supplies.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return true;
            }

            int amount = Math.Min(SuppliesPerGather, Supplies);
            int seconds = amount * MillisecondsPerSupply / 1000;
            string kind = Fresh ? "battlefield supplies" : "supplies";
            player.Out.SendMessage($"You begin gathering {amount} {kind}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendTimerWindow($"Gathering {kind}", seconds);
            player.Emote(eEmote.PlayerPickup);

            ECSGameTimer timer = new(player, GatherTick, PickupAnimationMilliseconds);
            timer.Properties.SetProperty("pile", this);
            timer.Properties.SetProperty("amount", amount);
            timer.Properties.SetProperty("doneAt", GameLoop.GameLoopTime + amount * MillisecondsPerSupply);
            timer.Properties.SetProperty("start", new Point3D(player.X, player.Y, player.Z));
            player.TempProperties.SetProperty(GatherTimerProperty, timer);
            return true;
        }

        /// <summary>Plays the pick-up animation again until the gather is done, then hands the supplies over.</summary>
        private static int GatherTick(ECSGameTimer timer)
        {
            if (timer.Owner is not GamePlayer player)
                return 0;
            GameSupplyPile pile = timer.Properties.GetProperty<GameSupplyPile>("pile");
            long doneAt = timer.Properties.GetProperty<long>("doneAt");
            Point3D start = timer.Properties.GetProperty<Point3D>("start");

            string interrupted = null;
            if (!player.IsAlive || player.ObjectState != eObjectState.Active)
                interrupted = string.Empty;
            else if (pile == null || pile.ObjectState != eObjectState.Active || pile.Supplies <= 0)
                interrupted = "The pile is gone.";
            else if (start.GetDistanceTo(player) > GatherMoveTolerance)
                interrupted = "Moving interrupts your gathering.";
            else if (player.IsCasting || player.attackComponent.AttackState)
                interrupted = "You stop gathering.";
            if (interrupted != null)
            {
                Stop(player, timer);
                if (interrupted.Length > 0)
                    player.Out.SendMessage(interrupted, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return 0;
            }

            long now = GameLoop.GameLoopTime;
            if (now < doneAt)
            {
                player.Emote(eEmote.PlayerPickup);
                return (int) Math.Min(PickupAnimationMilliseconds, doneAt - now);
            }

            Stop(player, timer);
            pile.Finish(player, timer.Properties.GetProperty<int>("amount"));
            return 0;
        }

        private static void Stop(GamePlayer player, ECSGameTimer timer)
        {
            if (player.TempProperties.GetProperty<ECSGameTimer>(GatherTimerProperty) == timer)
                player.TempProperties.RemoveProperty(GatherTimerProperty);
            player.Out.SendCloseTimerWindow();
        }

        private void Finish(GamePlayer player, int amount)
        {
            int given;

            lock (this)
            {
                if (Supplies <= 0 || ObjectState != eObjectState.Active)
                    return;

                given = SupplyStore.Give(player, Math.Min(amount, Supplies), Fresh);
                Supplies -= given;
            }

            if (given <= 0)
            {
                player.Out.SendMessage("You cannot carry any more supplies.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            string kind = Fresh ? "battlefield supplies" : "supplies";
            player.Out.SendMessage(Supplies > 0
                ? $"You gather {given} {kind}. {Supplies} are left in the pile."
                : $"You gather the last {given} {kind}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (Supplies <= 0)
            {
                Delete();
                return;
            }

            UpdateName();

            foreach (GamePlayer nearby in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                ClientService.UpdateObjectForPlayer(nearby, this);
        }

        public override void Delete()
        {
            base.Delete();
            SiegeSupplyPileService.Forget(this);
        }
    }
}
