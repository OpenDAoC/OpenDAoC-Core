using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS
{
    public class DirtyTricksECSGameEffect : ECSGameAbilityEffect
    {
        public DirtyTricksECSGameEffect(in ECSGameEffectInitParams initParams)
            : base(initParams)
        {
            EffectType = eEffect.DirtyTricks;
        }

        public override ushort Icon { get { return 478; } }
        public override string Name { get { return LanguageMgr.GetTranslation(((GamePlayer)Owner).Client, "Skill.Ability.DirtyTricks.Name"); } }
        public override bool HasPositiveEffect { get { return true; } }

        public override void OnStartEffect()
        {
            foreach (GamePlayer player in Owner.GetPlayersInRadius(500))
            {
                player.Out.SendSoundEffect(163, 0, 0, 0, 0, 0);
            }
        }

        public override void OnStopEffect()
        {

        }

        public void EventHandler(AttackData attackData)
        {
            if (attackData == null)
                return;
            if (attackData.AttackResult != eAttackResult.HitUnstyled
                && attackData.AttackResult != eAttackResult.HitStyle)
                return;
            if (attackData.Target == null)
                return;
            GameLiving target = attackData.Target;
            if (target == null)
                return;
            if (target.ObjectState != GameObject.eObjectState.Active)
                return;
            if (target.IsAlive == false)
                return;
            GameLiving attacker = Owner;
            if (attacker == null)
                return;
            if (attacker.ObjectState != GameObject.eObjectState.Active)
                return;
            if (attacker.IsAlive == false)
                return;
            if (attackData.Weapon == null)
                return; // no weapon attack

            if (!target.effectListComponent.ContainsEffectForEffectType(eEffect.DirtyTricksDetrimental))
                ECSGameEffectFactory.Create(new(target, 10000, 1), Owner, static (in i, attacker) => new DirtyTricksDetrimentalECSGameEffect(i, attacker));
        }
    }
}

namespace DOL.GS
{
    public class DirtyTricksDetrimentalECSGameEffect : ECSGameAbilityEffect
    {
        private const int VALUE = 35;

        private readonly GameLiving _attacker;

        public DirtyTricksDetrimentalECSGameEffect(in ECSGameEffectInitParams initParams, GameLiving attacker) : base(initParams)
        {
            EffectType = eEffect.DirtyTricksDetrimental;
            _attacker = attacker;
        }

        public override ushort Icon => 478;

        public override string Name
        {
            get
            {
                if (Owner != null && Owner is GamePlayer player && player.Client != null)
                    return LanguageMgr.GetTranslation(player.Client, "Skill.Ability.DirtyTricks.Name");

                return LanguageMgr.GetTranslation(LanguageMgr.DefaultLanguage, "Skill.Ability.DirtyTricks.Name");
            }
        }

        public override bool HasPositiveEffect => false;

        // The victim may be a monster, which has no client to take a language from.
        private string Language => OwnerPlayer?.Client?.Account?.Language ?? LanguageMgr.DefaultLanguage;

        public override void OnStartEffect()
        {
            if (Owner == null)
                return;

            Owner.DebuffCategory[eProperty.FumbleChance] += VALUE;

            // Message: "{0} flings a cloud of dirt in your eyes!"
            OwnerPlayer?.Out.SendMessage(LanguageMgr.GetTranslation(Language, "Effects.DirtyTricks.EffectStart", _attacker.GetName(0, true)), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            // Message: "{0} throws dirt in {1}'s eyes!"
            Message.SystemToArea(Owner, LanguageMgr.GetTranslation(Language, "Effects.DirtyTricks.AreaEffectStart",  _attacker.GetName(0, true), Owner.GetName(0, true)), eChatType.CT_System, [_attacker, Owner]);

        }

        public override void OnStopEffect()
        {
            if (Owner == null)
                return;

            Owner.DebuffCategory[eProperty.FumbleChance] -= VALUE;

            // Message: "You can see clearly again."
            OwnerPlayer?.Out.SendMessage(LanguageMgr.GetTranslation(Language, "Effects.DirtyTricks.EffectCancel"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            // Message: "{0} can see clearly again."
            Message.SystemToArea(Owner, LanguageMgr.GetTranslation(Language, "Effects.DirtyTricks.AreaEffectCancel", Owner.GetName(0, true)), eChatType.CT_System, OwnerPlayer);
        }
    }
}
