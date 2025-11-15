using DOL.GS.PacketHandler;
using DOL.AI.Brain;

namespace DOL.GS
{
    /// <summary>
    /// Battle Yell Taunt Effect - Forces a pet to attack the caster for 30 seconds
    /// Similar to Severing the Tether but forces attack on Battle Yell caster instead of owner
    /// </summary>
    public class BattleYellTauntECSEffect : ECSGameAbilityEffect
    {
        /// <summary>
        /// The living that used Battle Yell and forced the taunt
        /// </summary>
        public GameLiving TauntSource { get; private set; }

        public override ushort Icon => 411; // Taunt icon
        public override string Name => "Battle Yell";
        public override bool HasPositiveEffect => false;

        public BattleYellTauntECSEffect(in ECSGameEffectInitParams initParams, GameLiving tauntSource)
            : base(initParams)
        {
            EffectType = eEffect.BattleYellTaunt;
            TauntSource = tauntSource;
        }

        public override void OnStartEffect()
        {
            if (Owner is not GameNPC pet)
                return;

            if (pet.Brain is IControlledBrain controlledBrain)
            {
                // Disable pet control (similar to Severing the Tether)
                pet.IsConfused = true;

                if (controlledBrain.Owner is GamePlayer ownerPlayer)
                {
                    ownerPlayer.Out.SendMessage($"{TauntSource.Name}'s battle yell enrages {pet.Name}!",
                        eChatType.CT_Spell, eChatLoc.CL_SystemWindow);

                    // Close pet window to prevent owner commands
                    ownerPlayer.Out.SendPetWindow(null, ePetWindowAction.Close, 0, 0);
                }

                // Force pet to attack the Battle Yell caster
                pet.TargetObject = TauntSource;
                if (!pet.attackComponent.AttackState)
                    pet.attackComponent.RequestStartAttack();
            }
        }

        public override void OnStopEffect()
        {
            if (Owner is not GameNPC pet)
                return;

            // Only do cleanup if pet is still alive
            if (pet.IsAlive && pet.Brain is IControlledBrain controlledBrain)
            {
                // Re-enable pet control if no other confusion effects
                if (EffectListService.GetEffectOnTarget(pet, eEffect.Confusion) == null)
                    pet.IsConfused = false;

                if (controlledBrain.Owner is GamePlayer ownerPlayer)
                {
                    // Notify pet owner
                    ownerPlayer.Out.SendMessage($"{pet.Name} is no longer enraged by the battle yell.",
                        eChatType.CT_SpellExpires, eChatLoc.CL_SystemWindow);

                    // Reopen pet window with current states
                    ownerPlayer.Out.SendPetWindow(pet, ePetWindowAction.Open, controlledBrain.AggressionState, controlledBrain.WalkState);
                }

                // Notify the Battle Yell caster
                if (TauntSource is GamePlayer caster)
                {
                    caster.Out.SendMessage($"Your battle yell's effect on {pet.Name} has expired.",
                        eChatType.CT_SpellExpires, eChatLoc.CL_SystemWindow);
                }

                // Broadcast expiration to nearby players
                foreach (GamePlayer player in pet.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                {
                    if (player != controlledBrain.Owner && player != TauntSource)
                    {
                        player.Out.SendMessage($"{pet.Name} is no longer enraged.",
                            eChatType.CT_SpellExpires, eChatLoc.CL_SystemWindow);
                    }
                }

                // Clear forced target to allow pet to return to normal behavior
                if (pet.TargetObject == TauntSource)
                {
                    pet.TargetObject = null;
                    pet.StopAttack();
                }
            }
        }

        /// <summary>
        /// Returns the forced taunt target if it's still valid
        /// </summary>
        public GameLiving GetForcedTarget()
        {
            if (TauntSource == null || !TauntSource.IsAlive ||
                TauntSource.ObjectState != GameObject.eObjectState.Active)
            {
                return null;
            }

            // Check if we're allowed to attack the taunt source
            if (!GameServer.ServerRules.IsAllowedToAttack(Owner, TauntSource, true))
            {
                return null;
            }

            return TauntSource;
        }
    }
}
