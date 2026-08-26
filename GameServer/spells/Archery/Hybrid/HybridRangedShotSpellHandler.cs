using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Language;

namespace DOL.GS.Spells
{
    /// <summary>
    /// Base for every "hybrid" ranged-weapon shot (bow archery, crossbow/shortbow Shoot, thrown-weapon Throw):
    /// a real spell cast (cast bar + normal CastingComponent queueing) whose cast time is the player's weapon
    /// draw time. On completion the shot is fired through the same WeaponAction pipeline the normal ranged-attack
    /// draw already uses, instead of applying a generic spell effect.
    /// </summary>
    public abstract class HybridRangedShotSpellHandler : SpellHandler
    {
        public override SpellCostType CostType => SpellCostType.Endurance;

        // Overrides the default "You begin casting a X spell!" text with archery-flavored wording, matching
        // the style of 'AtlasOF_VolleyECSEffect.PrepareBow's "You prepare to shoot. ({time}s)" message.
        // '_calculatedCastTime' (set right before this is called, in 'SpellHandler.Tick') is private on the
        // base class, so the draw time is recomputed here instead — deterministic, so this yields the same value.
        public override void SendSpellMessages()
        {
            double seconds = CalculateCastingTime() * 0.001;
            MessageToCaster($"You prepare a {Spell.Name}. ({seconds:0.0}s)", eChatType.CT_Spell);
        }

        // "...your spell is interrupted!" -> "...your shot is interrupted!" for the archery-flavored casts.
        protected override string GetSpellInterruptedMessage(GameLiving attacker)
        {
            return $"{attacker.GetName(0, true)} attacks you and your shot is interrupted!";
        }

        /// <summary>
        /// Which weapon type this shot requires to be active (bow types for archery, Crossbow/Fired for
        /// Shoot, Thrown for Throw).
        /// </summary>
        protected abstract bool IsValidWeapon(eObjectType weaponType);

        public override bool CheckBeginCast(GameLiving selectedTarget)
        {
            if (Caster is not GamePlayer player)
                return false;

            if (!Properties.ENABLE_HYBRID_ARCHERY)
            {
                MessageToCaster("This ability is temporarily disabled.", eChatType.CT_System);
                return false;
            }

            if (player.ActiveWeaponSlot != eActiveWeaponSlot.Distance || player.ActiveWeapon == null ||
                !IsValidWeapon((eObjectType) player.ActiveWeapon.Object_Type))
            {
                MessageToCaster(LanguageMgr.GetTranslation(player.Client.Account.Language, "Skill.Ability.CannotUse.CriticalShot.NoRangedWeapons"), eChatType.CT_Important);
                return false;
            }

            if (player.IsSitting)
            {
                MessageToCaster(LanguageMgr.GetTranslation(player.Client.Account.Language, "Skill.Ability.CannotUse.CriticalShot.MustBeStanding"), eChatType.CT_YouHit);
                return false;
            }

            if (player.attackComponent.AttackState)
            {
                MessageToCaster(LanguageMgr.GetTranslation(player.Client.Account.Language, "Skill.Ability.CriticalShot.AlreadyFiring"), eChatType.CT_Important);
                return false;
            }

            // 'IsAmmoCompatible' only reflects the last call to 'UpdateAmmo', so it must be refreshed here.
            player.rangeAttackComponent.UpdateAmmo(player.ActiveWeapon);

            if (!player.rangeAttackComponent.IsAmmoCompatible)
            {
                MessageToCaster(LanguageMgr.GetTranslation(player.Client.Account.Language, "GamePlayer.StartAttack.CantUseQuiver"), eChatType.CT_YouHit);
                return false;
            }

            if (!base.CheckBeginCast(selectedTarget))
                return false;

            // Draw animation for the cast itself; mirrors 'AttackAction.PrepareRangedAttack's initial 'Aim' branch.
            int model = player.ActiveWeapon == null ? 0 : player.ActiveWeapon.Model;

            foreach (GamePlayer playerInRadius in player.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                playerInRadius.Out.SendCombatAnimation(player, null, (ushort) model, 0, playerInRadius.Out.BowPrepare, 0x1A, 0x00, 0x00);

            return true;
        }

        public override int CalculateCastingTime()
        {
            // Same formula (and Quickness scaling) as a normal weapon draw.
            return Caster.attackComponent.AttackSpeed(Caster.ActiveWeapon);
        }

        public override int PowerCost(GameLiving target) => 0;

        public override int CalculateEnduranceCost() => 0; // Endurance is charged manually in 'FireArrow', matching each shot type's real cost.

        public override bool StartSpell(GameLiving target)
        {
            PerformShot(target);
            return true;
        }

        protected abstract void PerformShot(GameLiving target);

        /// <summary>
        /// Fires the shot through the normal 'WeaponAction' pipeline (same trick 'AtlasOF_VolleyECSEffect.MakeAttack' uses),
        /// instead of running back through the normal draw state machine a second time.
        /// </summary>
        /// <param name="flightOrigin">Point the projectile travel time is measured from; defaults to 'target' (used by Volley to measure from the ground target instead).</param>
        protected void FireArrow(GameLiving target, eRangedAttackType rangedAttackType, double effectiveness, IPoint3D flightOrigin = null)
        {
            GamePlayer player = (GamePlayer) Caster;
            RangeAttackComponent rangeAttackComponent = player.rangeAttackComponent;
            rangeAttackComponent.RangedAttackType = rangedAttackType;
            rangeAttackComponent.RemoveEnduranceAndAmmoOnShot();

            DbInventoryItem weapon = player.ActiveWeapon;
            DbInventoryItem ammo = rangeAttackComponent.Ammo;
            int attackSpeed = player.attackComponent.AttackSpeed(weapon);
            int ticksToTarget = player.GetDistanceTo(flightOrigin ?? target) * 1000 / RangeAttackComponent.PROJECTILE_FLIGHT_SPEED;
            byte flightDuration = (byte) (ticksToTarget > 350 ? 1 + (ticksToTarget - 350) / 75 : 1);
            int model = weapon == null ? 0 : weapon.Model;

            // Thrown weapons' 'BowShoot' animation doesn't cancel their 'BowPrepare' on its own, and 'BowPrepare'
            // resumes after — matches the special case in 'AttackAction.PrepareRangedAttack'.
            bool cancelPrepareAnimation = weapon != null && (eObjectType) weapon.Object_Type is eObjectType.Thrown;

            foreach (GamePlayer playerInRadius in player.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (cancelPrepareAnimation)
                    playerInRadius.Out.SendInterruptAnimation(player);

                playerInRadius.Out.SendCombatAnimation(player, target, (ushort) model, 0x00, playerInRadius.Out.BowShoot, flightDuration, 0x00, target.HealthPercent);
            }

            new ECSGameTimer(player, timer =>
            {
                AttackComponent attackComponent = player.attackComponent;
                attackComponent.weaponAction = new WeaponAction(player, target, weapon, effectiveness, attackSpeed, rangedAttackType, ammo);
                attackComponent.weaponAction.Execute();
                attackComponent.weaponAction = null;
                return 0;
            }, ticksToTarget);

            rangeAttackComponent.RangedAttackType = eRangedAttackType.Normal;
        }

        protected HybridRangedShotSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }
    }
}
