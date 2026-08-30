using System;
using DOL.AI.Brain;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>
    /// Stationary, non-attacking objective at a supply camp. It can only be damaged once the camp's
    /// guard and siege merchant are dead. Destroying it flips the camp to the killer's realm.
    /// </summary>
    public class GameSupplyCrate : GameNPC
    {
        public const ushort CRATE_MODEL = 3473;

        private const ushort ENEMY_SCAN_RADIUS = 2500;

        private int _enemyCount = 1;

        public GameSupplyCamp Camp { get; }

        public GameSupplyCrate(GameSupplyCamp camp) : base(new BlankBrain())
        {
            Camp = camp;
            Name = "supply crate";
            Model = CRATE_MODEL;
            Level = 50;
            Size = 100;
            MaxSpeedBase = 0;
            RespawnInterval = -1;
            Health = MaxHealth;
        }

        public override int MaxHealth => Properties.CAMP_CRATE_HEALTH * Math.Max(1, _enemyCount);

        public override RewardEligibility RewardStatus => RewardEligibility.DeniedInvalid;

        public override bool AddToWorld()
        {
            if (!base.AddToWorld())
                return false;

            Restock();
            return true;
        }

        public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
        {
            if (Camp == null || !IsAlive)
                return;

            GamePlayer attacker = ResolvePlayer(source);

            if (attacker != null && attacker.Realm == Camp.Realm)
            {
                attacker.Out.SendMessage("The supply crate belongs to your realm.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                return;
            }

            int immunity = Camp.GetCaptureImmunityRemaining();

            if (immunity > 0)
            {
                attacker?.Out.SendMessage($"The supply crate is still being fortified and cannot be damaged for another {GameSupplyCamp.FormatDuration(immunity)}.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                return;
            }

            if (Camp.AreDefendersAlive)
            {
                attacker?.Out.SendMessage("The camp's defenders must be slain before the supply crate can be damaged.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                return;
            }

            RefreshEnemyCount();

            Health -= damageAmount + criticalAmount;

            if (!IsAlive)
            {
                Health = 0;
                Die(source);
            }
        }

        /// <summary>
        /// The crate is never removed from the world - it hands the camp to the killer's realm and restocks itself.
        /// </summary>
        public override void Die(GameObject killer)
        {
            GamePlayer capturer = ResolvePlayer(killer);

            if (Camp != null && capturer != null && capturer.Realm != Camp.Realm)
            {
                Camp.OnCaptured(capturer);
                Realm = Camp.Realm;
                ClientService.UpdateNpcForPlayers(this);
            }

            Restock();
        }

        private void Restock()
        {
            _enemyCount = CountNearbyEnemies();
            Health = MaxHealth;
        }

        /// <summary>
        /// Damage already dealt is absolute, so an arriving attacker adds his share of health to what is left,
        /// and a leaving one only ever trims the crate back down to its new maximum.
        /// </summary>
        private void RefreshEnemyCount()
        {
            int previousMaxHealth = MaxHealth;
            _enemyCount = CountNearbyEnemies();
            int gained = MaxHealth - previousMaxHealth;

            if (gained > 0)
                Health += gained;
            else if (Health > MaxHealth)
                Health = MaxHealth;
        }

        private int CountNearbyEnemies()
        {
            if (Camp == null)
                return 1;

            int count = 0;

            foreach (GamePlayer player in GetPlayersInRadius(ENEMY_SCAN_RADIUS))
            {
                if (player.IsAlive && player.Realm != Camp.Realm)
                    count++;
            }

            return Math.Max(1, count);
        }

        private static GamePlayer ResolvePlayer(GameObject source)
        {
            if (source is GamePlayer player)
                return player;

            if (source is GameNPC npc && npc.Brain is IControlledBrain brain)
                return brain.GetLivingOwner() as GamePlayer;

            return null;
        }
    }
}
