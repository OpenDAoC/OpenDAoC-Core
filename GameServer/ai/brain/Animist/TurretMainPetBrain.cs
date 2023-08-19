using DOL.GS;

namespace DOL.AI.Brain;

public class TurretMainPetBrain : TurretBrain
{
    public TurretMainPetBrain(GameLiving owner) : base(owner)
    {
    }

    public override void FollowOwner()
    {
        if (Body.IsAttacking)
            Body.StopAttack();
        if (Body.IsCasting)
            return;

        if (Owner is GamePlayer
            && IsMainPet
            && ((GamePlayer) Owner).CharacterClass.ID != (int) eCharacterClass.Theurgist)
            Body.Follow(Owner, MIN_OWNER_FOLLOW_DIST, MAX_OWNER_FOLLOW_DIST);
        else if (Owner is GameNPC)
            Body.Follow(Owner, MIN_OWNER_FOLLOW_DIST, MAX_OWNER_FOLLOW_DIST);
    }

    public override void Follow(GameObject target)
    {
        WalkState = eWalkState.Follow;
        Body.Follow(target, MIN_OWNER_FOLLOW_DIST, MAX_OWNER_FOLLOW_DIST);
    }

    protected override void OnFollowLostTarget(GameObject target)
    {
        if (target == Owner)
        {
            Body.Die(Body);
            return;
        }

        FollowOwner();
    }

    public override void Goto(GameObject target)
    {
        m_tempX = target.X;
        m_tempY = target.Y;
        m_tempZ = target.Z;
        WalkState = eWalkState.GoTarget;
        Body.StopFollowing();
        Body.PathTo(target, Body.MaxSpeed);
    }

    public override void ComeHere()
    {
        m_tempX = Owner.X;
        m_tempY = Owner.Y;
        m_tempZ = Owner.Z;
        WalkState = eWalkState.ComeHere;
        Body.StopFollowing();
        Body.PathTo(Owner, Body.MaxSpeed);
    }

    public override void Stay()
    {
        m_tempX = Body.X;
        m_tempY = Body.Y;
        m_tempZ = Body.Z;
        WalkState = eWalkState.Stay;
        Body.StopMoving();
    }
}