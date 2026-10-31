using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading;
using DOL.GS.Bots;

namespace DOL.GS
{
    /// <summary>
    /// Holds a static item in the world that will disappear after some interval
    /// </summary>
    public abstract class GameStaticItemTimed : GameStaticItem
    {
        // World drops can outlive a bot by several minutes. Keep the owner identity and pickup
        // behavior, but do not let the drop keep the whole BotPlayer graph alive.
        private static readonly ConditionalWeakTable<BotPlayer, WeakBotItemOwner> _botOwnerHandles = new();

        protected Lock _pickUpLock = new();
        private uint _removeDelay = ServerProperties.Properties.WORLD_ITEM_DECAY_TIME;
        private RemoveItemAction _removeItemAction;

        // Make sure to use our custom comparer. This allows players logging back in to pick up items dropped during their previous session.
        public HashSet<IGameStaticItemOwner> Owners { get; private set; } = new(new IGameStaticItemOwner.OwnerEqualityComparer());

        public GameStaticItemTimed() : base() { }

        public GameStaticItemTimed(uint vanishTicks): this()
        {
            if (vanishTicks > 0)
                _removeDelay = vanishTicks;
        }

        public uint RemoveDelay
        {
            get => _removeDelay;
            set
            {
                if (value > 0)
                    _removeDelay = value;

                if (_removeItemAction?.IsAlive == true)
                    _removeItemAction.Start((int) _removeDelay);
            }
        }

        public override bool AddToWorld()
        {
            if (!base.AddToWorld())
                return false;

            _removeItemAction ??= new RemoveItemAction(this);
            _removeItemAction.Start((int) _removeDelay);
            return true;
        }

        public override bool RemoveFromWorld()
        {
            if (base.RemoveFromWorld())
            {
                _removeItemAction?.Stop();
                return true;
            }

            return false;
        }

        public override void Delete()
        {
            try
            {
                base.Delete();
            }
            finally
            {
                // RemoveFromWorld is also used temporarily by loot rolls. Only Delete means that
                // the item can never be picked up again, so clear owners here rather than there.
                lock (_pickUpLock)
                    Owners.Clear();
            }
        }

        public void AddOwner(IGameStaticItemOwner owner)
        {
            if (owner is BotPlayer bot)
                owner = _botOwnerHandles.GetValue(bot, static player => new WeakBotItemOwner(player));

            Owners.Add(owner);
        }

        internal static bool TryGetGamePlayerOwner(IGameStaticItemOwner owner, out GamePlayer player)
        {
            if (owner is GamePlayer gamePlayer)
            {
                player = gamePlayer;
                return true;
            }

            if (owner is WeakBotItemOwner weakBot && weakBot.TryGetBot(out BotPlayer bot))
            {
                player = bot;
                return true;
            }

            player = null;
            return false;
        }

        public bool IsOwner(GamePlayer player)
        {
            if (Owners.Contains(player) || Owners.Contains(player.Group))
                return true;

            BattleGroup battleGroup = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);
            return battleGroup != null && Owners.Contains(battleGroup);
        }

        public void AssertLockAcquisition()
        {
            if (!_pickUpLock.IsHeldByCurrentThread)
                throw new InvalidOperationException($"{Name} is not locked by the current thread.");
        }

        public abstract TryPickUpResult TryAutoPickUp(IGameStaticItemOwner itemOwner);
        public abstract TryPickUpResult TryPickUp(GamePlayer source, IGameStaticItemOwner itemOwner);

        protected class RemoveItemAction : ECSGameTimerWrapperBase
        {
            public RemoveItemAction(GameStaticItemTimed item) : base(item) { }

            protected override int OnTick(ECSGameTimer timer)
            {
                (timer.Owner as GameStaticItemTimed).Delete();
                return 0;
            }
        }

        private sealed class WeakBotItemOwner : IGameStaticItemOwner
        {
            private readonly WeakReference<BotPlayer> _bot;
            private readonly string _name;
            private readonly object _comparand;

            public WeakBotItemOwner(BotPlayer bot)
            {
                _bot = new WeakReference<BotPlayer>(bot);
                _name = bot.Name;
                _comparand = bot.GameStaticItemOwnerComparand;
            }

            public string Name => _name;
            public object GameStaticItemOwnerComparand => _comparand;

            internal bool TryGetBot(out BotPlayer bot)
            {
                return _bot.TryGetTarget(out bot) && bot.ObjectState is not eObjectState.Deleted;
            }

            private bool TryGetOwner(out IGameStaticItemOwner owner)
            {
                if (TryGetBot(out BotPlayer bot))
                {
                    owner = bot;
                    return true;
                }

                owner = null;
                return false;
            }

            public TryPickUpResult TryAutoPickUpMoney(GameMoney money) =>
                TryGetOwner(out IGameStaticItemOwner owner)
                    ? owner.TryAutoPickUpMoney(money)
                    : TryPickUpResult.DoesNotWant;

            public TryPickUpResult TryAutoPickUpItem(WorldInventoryItem item) =>
                TryGetOwner(out IGameStaticItemOwner owner)
                    ? owner.TryAutoPickUpItem(item)
                    : TryPickUpResult.DoesNotWant;

            public TryPickUpResult TryPickUpMoney(GamePlayer source, GameMoney money) =>
                TryGetOwner(out IGameStaticItemOwner owner)
                    ? owner.TryPickUpMoney(source, money)
                    : TryPickUpResult.DoesNotWant;

            public TryPickUpResult TryPickUpItem(GamePlayer source, WorldInventoryItem item) =>
                TryGetOwner(out IGameStaticItemOwner owner)
                    ? owner.TryPickUpItem(source, item)
                    : TryPickUpResult.DoesNotWant;
        }
    }

    public interface IGameStaticItemOwner
    {
        // The pick up methods aren't thread safe in respect to the object being picked up, and are intended to be called from `GameStaticItemTimed` only.

        string Name { get; }
        object GameStaticItemOwnerComparand { get; } // Used by `GameStaticItemOwnerEqualityComparer`. Can be null, in which case it will defer to the object's `Equals` and `GetHashCode`.
        TryPickUpResult TryAutoPickUpMoney(GameMoney money);
        TryPickUpResult TryAutoPickUpItem(WorldInventoryItem item);
        TryPickUpResult TryPickUpMoney(GamePlayer source, GameMoney money); // Expected to return false only if the object shouldn't try to pick up the item at all.
        TryPickUpResult TryPickUpItem(GamePlayer source, WorldInventoryItem item); // Expected to return false only if the object shouldn't try to pick up the item at all.

        public class ItemOwnerTotalDamagePair
        {
            public IGameStaticItemOwner Owner { get; set; }
            public double Damage { get; set; }

            public ItemOwnerTotalDamagePair() { }

            public ItemOwnerTotalDamagePair(IGameStaticItemOwner owner, double damage)
            {
                Owner = owner;
                Damage = damage;
            }
        }

        public class OwnerEqualityComparer : IEqualityComparer<IGameStaticItemOwner>
        {
            public bool Equals(IGameStaticItemOwner x, IGameStaticItemOwner y)
            {
                return x.GameStaticItemOwnerComparand != null && y.GameStaticItemOwnerComparand != null ?
                    x.GameStaticItemOwnerComparand == y.GameStaticItemOwnerComparand :
                    x.Equals(y);
            }

            public int GetHashCode([DisallowNull] IGameStaticItemOwner obj)
            {
                return obj.GameStaticItemOwnerComparand != null ?
                    obj.GameStaticItemOwnerComparand.GetHashCode() :
                    obj.GetHashCode();
            }
        }
    }

    public enum TryPickUpResult
    {
        Success,    // The item was picked up.
        Blocked,    // The item couldn't be picked up due to inventory being full, player not in range, etc.
        DoesNotWant // The item is rejected due to player, group, or battlegroup settings.
    }
}
