using DOL.AI.Brain;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>
    /// Stationary, non-attacking objective at a supply camp. Destroying it flips the camp to the killer's realm.
    /// </summary>
    public class GameSupplyCrate : GameNPC
    {
        public const ushort CRATE_MODEL = 3473;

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

        public override int MaxHealth => Properties.CAMP_CRATE_HEALTH;

        public override RewardEligibility RewardStatus => RewardEligibility.DeniedInvalid;

        public override bool AddToWorld()
        {
            if (!base.AddToWorld())
                return false;

            Health = MaxHealth;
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

            Health = MaxHealth;

            if (Camp == null || capturer == null || capturer.Realm == Camp.Realm)
                return;

            Camp.OnCaptured(capturer);
            Realm = Camp.Realm;
            ClientService.UpdateNpcForPlayers(this);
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
