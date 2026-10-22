using DOL.AI.Brain;
using DOL.GS;

namespace Blackthorn.GS;

/// <summary>
/// Stationary worker that periodically plays a client-side gathering animation.
/// </summary>
public abstract class GatheringWorker : GameNPC
{
    private const int MinAnimationDelayMs = 1600;
    private const int MaxAnimationDelayMs = 1900;
    private const byte UnstyledHit = 0x0A;
    private const byte TargetHealthPercent = 100;

    private ClientAnimationTarget _animationTarget;
    private bool _movingWithAnimationTarget;

    protected GatheringWorker() : base(new GatheringWorkerBrain()) { }

    protected abstract string WorkerName { get; }
    protected abstract ushort ToolModel { get; }
    protected abstract int AnimationStyle { get; }
    protected abstract ushort GetWorkerModel(eRealm realm);
    protected abstract GameNpcInventoryTemplate GetEquipment(eRealm realm);

    public override bool AddToWorld()
    {
        if (Brain is not GatheringWorkerBrain)
            SetOwnBrain(new GatheringWorkerBrain());

        if (attackComponent.AttackState)
            attackComponent.StopAttack();

        Configure();

        if (!base.AddToWorld())
            return false;

        if (!EnsureAnimationTarget())
        {
            RemoveAnimationTarget();
            base.RemoveFromWorld();
            return false;
        }

        TargetObject = null;
        attackComponent.AttackState = true;
        return true;
    }

    public override bool RemoveFromWorld()
    {
        if (attackComponent.AttackState)
            attackComponent.StopAttack();

        if (!_movingWithAnimationTarget)
            RemoveAnimationTarget();

        return base.RemoveFromWorld();
    }

    public override bool MoveTo(ushort regionID, int x, int y, int z, ushort heading)
    {
        _movingWithAnimationTarget = true;

        try
        {
            return base.MoveTo(regionID, x, y, z, heading);
        }
        finally
        {
            _movingWithAnimationTarget = false;

            if (ObjectState != eObjectState.Active)
                RemoveAnimationTarget();
        }
    }

    public override bool MoveInRegion(ushort regionID, int x, int y, int z, ushort heading)
    {
        if (!base.MoveInRegion(regionID, x, y, z, heading))
            return false;

        return EnsureAnimationTarget();
    }

    // Workers continue their ambient animation without nearby players.
    public override bool IsVisibleToPlayers => true;

    public override bool IsAggressive => false;

    public override void StartAttack(GameObject target)
    {
        TargetObject = null;

        if (ObjectState == eObjectState.Active)
            attackComponent.AttackState = true;
    }

    private void Configure()
    {
        Name = WorkerName;
        Model = GetWorkerModel(Realm);
        Flags |= eFlags.PEACE;
        MaxSpeedBase = 0;
        RoamingRange = 0;
        StopMoving();
        Inventory = GetEquipment(Realm);
        SwitchWeapon(eActiveWeaponSlot.TwoHanded);
    }

    private void PlayAnimation()
    {
        if (ObjectState != eObjectState.Active || !IsAlive || IsMoving || !EnsureAnimationTarget())
            return;

        TargetObject = null;
        attackComponent.AttackState = true;

        ClientAnimationTarget animationTarget = _animationTarget;
        ushort toolModel = ToolModel;
        int animationStyle = AnimationStyle;

        foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
        {
            player.Out.SendCombatAnimation(
                this,
                animationTarget,
                toolModel,
                0,
                animationStyle,
                0,
                UnstyledHit,
                TargetHealthPercent);
        }
    }

    private bool EnsureAnimationTarget()
    {
        if (ObjectState != eObjectState.Active)
            return false;

        if (_animationTarget == null || _animationTarget.ObjectState == eObjectState.Deleted)
            _animationTarget = new ClientAnimationTarget();

        if (_animationTarget.ObjectState != eObjectState.Active)
        {
            if (!_animationTarget.Create(CurrentRegionID, X, Y, Z, Heading))
            {
                RemoveAnimationTarget();
                return false;
            }
        }
        else if (_animationTarget.CurrentRegionID != CurrentRegionID
                 || _animationTarget.X != X
                 || _animationTarget.Y != Y
                 || _animationTarget.Z != Z
                 || _animationTarget.Heading != Heading)
        {
            bool moved = _animationTarget.CurrentRegionID == CurrentRegionID
                ? _animationTarget.MoveInRegion(CurrentRegionID, X, Y, Z, Heading)
                : _animationTarget.MoveTo(CurrentRegionID, X, Y, Z, Heading);

            if (!moved)
            {
                RemoveAnimationTarget();
                return false;
            }
        }

        return true;
    }

    private void RemoveAnimationTarget()
    {
        if (_animationTarget == null)
            return;

        _animationTarget.Delete();
        _animationTarget = null;
    }

    private static int NextAnimationDelay() => Util.Random(MinAnimationDelayMs, MaxAnimationDelayMs);

    private sealed class GatheringWorkerBrain : BlankBrain
    {
        public GatheringWorkerBrain() => ThinkInterval = NextAnimationDelay();

        public override void Think()
        {
            if (Body is GatheringWorker worker)
                worker.PlayAnimation();

            ThinkInterval = NextAnimationDelay();
        }
    }

}
