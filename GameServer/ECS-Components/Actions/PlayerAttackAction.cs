using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Styles;
using DOL.Language;

namespace DOL.GS
{
    public class PlayerAttackAction : AttackAction
    {
        private readonly GamePlayer _playerOwner;

        public PlayerAttackAction(GamePlayer owner) : base(owner)
        {
            _playerOwner = owner;
        }

        public bool HasMeleeStyles()
        {
            if (StyleComponent == null || !StyleComponent.HasStyles())
                return false;

            return true;
        }

        protected override bool PrepareMeleeAttack()
        {
            _combatStyle = StyleComponent.GetStyleToUse();

            // Check if we still have enough endurance for the style and update `_weapon` if needed.
            if (_combatStyle != null)
            {
                DbInventoryItem styleWeapon = (eObjectType) _combatStyle.WeaponTypeRequirement is eObjectType.Shield ? _leftWeapon : _weapon;

                if (styleWeapon != null && !StyleProcessor.CheckEnduranceCost(_playerOwner, styleWeapon, _combatStyle))
                    _combatStyle = null;
                else
                    _weapon = styleWeapon;
            }

            return base.PrepareMeleeAttack();
        }

        protected override bool PrepareRangedAttack()
        {
            if (base.PrepareRangedAttack())
            {
                // This is also done in weaponAction.Execute(), but we must unstealth immediately if the call is delayed.
                if (_ticksToTarget > 0)
                    _playerOwner.Stealth(false);

                return true;
            }

            return false;
        }

        protected override void SendRangedAttackPrepareMessage()
        {
            if (_playerOwner.effectListComponent.ContainsEffectForEffectType(eEffect.Volley))
                return;

            string typeMsg = (eObjectType) _weapon.Object_Type is eObjectType.Thrown ? "throw" : "shot";
            string targetMsg = string.Empty;

            if (_target != null)
            {
                targetMsg = _playerOwner.IsWithinRadius(_target, _playerOwner.attackComponent.AttackRange) ?
                    LanguageMgr.GetTranslation(_playerOwner.Client.Account.Language, "GamePlayer.StartAttack.TargetInRange") :
                    LanguageMgr.GetTranslation(_playerOwner.Client.Account.Language, "GamePlayer.StartAttack.TargetOutOfRange");
            }

            int speed = _interval / 100;
            _playerOwner.Out.SendMessage(LanguageMgr.GetTranslation(_playerOwner.Client.Account.Language, "GamePlayer.StartAttack.YouPrepare", typeMsg, speed / 10, speed % 10, targetMsg), eChatType.CT_YouHit, eChatLoc.CL_SystemWindow);
        }

        protected override void PerformRangedAttack()
        {
            _playerOwner.rangeAttackComponent.RemoveEnduranceAndAmmoOnShot();
            base.PerformRangedAttack();

            if (_playerOwner.rangeAttackComponent.Ammo.Count == 0)
                _playerOwner.rangeAttackComponent.UpdateAmmo(_playerOwner.ActiveWeapon);
        }

        protected override bool FinalizeMeleeAttack(int attackSpeed)
        {
            if (base.FinalizeMeleeAttack(attackSpeed))
            {
                if (_playerOwner.UseDetailedCombatLog)
                    _playerOwner.Out.SendMessage($"Attack Speed: {_interval / 1000.0}s", eChatType.CT_ResistsChanged, eChatLoc.CL_SystemWindow);

                StyleComponent.NextCombatStyle = null;
                StyleComponent.NextCombatBackupStyle = null;
                return true;
            }

            return false;
        }

        protected override bool FinalizeRangedAttack()
        {
            bool stopAttack = false;

            if (_playerOwner.rangeAttackComponent.RangedAttackState is not eRangedAttackState.AimFireReload)
                stopAttack = true;
            else if (_playerOwner.Endurance < RangeAttackComponent.DEFAULT_ENDURANCE_COST)
            {
                stopAttack = true;
                _playerOwner.Out.SendMessage(LanguageMgr.GetTranslation(_playerOwner.Client.Account.Language, "GamePlayer.StartAttack.TiredUse", _weapon.Name), eChatType.CT_YouHit, eChatLoc.CL_SystemWindow);
            }
            else
            {
                DbInventoryItem ammo = _playerOwner.rangeAttackComponent.Ammo;

                if (ammo == null || ammo.Count == 0)
                    stopAttack = true;
            }

            if (stopAttack)
            {
                _playerOwner.rangeAttackComponent.RangedAttackState = eRangedAttackState.None;
                AttackComponent.StopAttack();
                return false;
            }

            return base.FinalizeRangedAttack();
        }

        protected override void InterruptAim(GameLiving attacker)
        {
            string language = _playerOwner.Client.Account.Language;
            string attackTypeMsg;

            if (_playerOwner.ActiveWeapon != null && (eObjectType) _playerOwner.ActiveWeapon.Object_Type is eObjectType.Thrown)
                attackTypeMsg = LanguageMgr.GetTranslation(language, "GamePlayer.Attack.Type.Throw");
            else
                attackTypeMsg = LanguageMgr.GetTranslation(language, "GamePlayer.Attack.Type.Shot");

            if (attacker is GameNPC npcAttacker)
                _playerOwner.Out.SendMessage(LanguageMgr.GetTranslation(language, "GamePlayer.Attack.Interrupted", attacker.GetName(0, true, language, npcAttacker), attackTypeMsg), eChatType.CT_YouHit, eChatLoc.CL_SystemWindow);
            else
                _playerOwner.Out.SendMessage(LanguageMgr.GetTranslation(language, "GamePlayer.Attack.Interrupted", attacker.GetName(0, true), attackTypeMsg), eChatType.CT_YouHit, eChatLoc.CL_SystemWindow);

            _playerOwner.attackComponent.StopAttack();
        }
    }
}
