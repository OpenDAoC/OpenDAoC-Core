using DOL.GS;
using DOL.GS.ServerProperties;

namespace DOL.AI.Brain;

public class TurretMainPetBrain : TurretBrain
{
    public TurretMainPetBrain(GameLiving owner) : base(owner)
    {
        FSM.ClearStates();

        FSM.Add(new TurretMainPetState_WAKING_UP(this));
        FSM.Add(new ControlledNPCState_PASSIVE(this));
        FSM.Add(new ControlledNPCState_DEFENSIVE(this));
        FSM.Add(new ControlledNPCState_AGGRO(this));
        FSM.Add(new StandardMobState_DEAD(this));

        FSM.SetCurrentState(eFSMStateType.WAKING_UP);
    }

    public override void Think()
    {
        if (!CheckSpells(eCheckSpellType.Defensive))
            CheckSpells(eCheckSpellType.Offensive);
        
        ControlledNpcBrain brain = this;
        GamePlayer playerOwner = brain.GetPlayerOwner();

        if (playerOwner != null)
        {
            // See if the pet is too far away, if so release it!
            if (brain.IsMainPet && !brain.Body.IsWithinRadius(brain.Owner, ControlledNpcBrain.MAX_OWNER_FOLLOW_DIST))
                playerOwner.CommandNpcRelease();
        }

        // Handle state changes.
        if (brain.AggressionState == eAggressionState.Aggressive)
            brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
        else if (brain.AggressionState == eAggressionState.Passive)
            brain.FSM.SetCurrentState(eFSMStateType.PASSIVE);

        // Handle pet movement.
        if (brain.WalkState == eWalkState.Follow && brain.Owner != null)
            brain.Follow(brain.Owner);

        // Cast defensive spells if applicable.
        brain.CheckSpells(StandardMobBrain.eCheckSpellType.Defensive);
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
        Awaken();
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
        Awaken();
        m_tempX = target.X;
        m_tempY = target.Y;
        m_tempZ = target.Z;
        WalkState = eWalkState.GoTarget;
        Body.StopFollowing();
        Body.PathTo(target, Body.MaxSpeed);
    }

    public override void ComeHere()
    {
        Awaken();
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

    //main turrets can follow the player around like a normally summoned pet,
    //but doing so prevents the player from casting any FnF turrets and will kill any active FnF turrets
    private void Awaken()
    {
        //kill all nearby FnF turrets when activating main turret follow mode
        foreach (GameNPC npc in Body.CurrentRegion.GetNPCsInRadius(Body, 10000, true))
        {
            if (npc is not TurretPet || npc.Brain is not TurretFNFBrain || !npc.IsAlive)
                continue;

            if (Owner.IsControlledNPC(npc))
                npc.Die(Owner);
        }
    }
}