using System;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.AI.Brain;

public class TurretMainPetBrain : TurretBrain
{
    private long LastFnFCheck = 0;
    private static int AWAKENED_CHECK_COOLDOWN = 10; //in seconds
    public bool Awakened = false;
    
    public TurretMainPetBrain(GameLiving owner) : base(owner)
    {
        FSM.ClearStates();

        FSM.Add(new TurretMainPetState_WAKING_UP(this));
        FSM.Add(new ControlledMobState_PASSIVE(this));
        FSM.Add(new ControlledMobState_DEFENSIVE(this));
        FSM.Add(new ControlledMobState_AGGRO(this));

        FSM.SetCurrentState(eFSMStateType.WAKING_UP);
    }

    public override void Think()
    {
        if (!CheckSpells(eCheckSpellType.Defensive))
            CheckSpells(eCheckSpellType.Offensive);
        
        ControlledMobBrain brain = this;
        GamePlayer playerOwner = brain.GetPlayerOwner();

        if (playerOwner != null)
        {
            // See if the pet is too far away, if so release it!
            if (brain.IsMainPet && !brain.Body.IsWithinRadius(brain.Owner, ControlledMobBrain.MAX_OWNER_FOLLOW_DIST))
                playerOwner.CommandNpcRelease();
        }

        // Handle state changes.
        if (brain.AggressionState == eAggressionState.Aggressive && brain.FSM.GetCurrentState().StateType != eFSMStateType.AGGRO)
            brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
        else if (brain.AggressionState == eAggressionState.Passive && brain.FSM.GetCurrentState().StateType != eFSMStateType.PASSIVE)
            brain.FSM.SetCurrentState(eFSMStateType.PASSIVE);

        // Handle pet movement.
        if (Awakened && brain.WalkState == eWalkState.Follow && brain.Owner != null)
            brain.Follow(brain.Owner);

        // Cast defensive spells if applicable.
        brain.CheckSpells(StandardMobBrain.eCheckSpellType.Defensive);
        
        if (Awakened && LastFnFCheck + (1000 * AWAKENED_CHECK_COOLDOWN) < GameLoop.GameLoopTime)
        {
            LastFnFCheck = GameLoop.GameLoopTime;
            AbsorbNearbyFnFs();
        }
        
        FSM.Think();
    }

    public override void FollowOwner()
    {
        if(!Awakened) Awaken();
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
        if(!Awakened) Awaken();
        WalkState = eWalkState.Follow;
        Body.Follow(target, MIN_OWNER_FOLLOW_DIST, MAX_OWNER_FOLLOW_DIST);
    }

    protected void OnFollowLostTarget(GameObject target)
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
        if (!Awakened) Awaken();
        
        var targetPosition = target ?? Owner.GroundTarget;
        m_tempX = targetPosition.X;
        m_tempY = targetPosition.Y;
        m_tempZ = targetPosition.Z;
        
        WalkState = eWalkState.GoTarget;
        Body.StopFollowing();
        Body.PathTo(new Point3D(m_tempX,m_tempY, m_tempZ), Body.MaxSpeed);
    }

    public override void ComeHere()
    {
        if(!Awakened) Awaken();
        m_tempX = Owner.X;
        m_tempY = Owner.Y;
        m_tempZ = Owner.Z;
        WalkState = eWalkState.ComeHere;
        Body.StopFollowing();
        Body.PathTo(Owner, Body.MaxSpeed);
    }

    public override void Stay()
    {
        Awakened = false;
        m_tempX = Body.X;
        m_tempY = Body.Y;
        m_tempZ = Body.Z;
        WalkState = eWalkState.Stay;
        Body.StopMoving();
        GetPlayerOwner()?.Out.SendMessage("Your pet digs its roots deep into the ground, drawing upon natural energies. You are once again able to control lesser turrets.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
    }

    private void Awaken()
    {
        Awakened = true;
        GetPlayerOwner()?.Out.SendMessage("You channel nature's power into your pet, causing it to awaken. You can no longer focus on controlling lesser turrets. Commanding your pet to 'Stay' will cause it to slumber once more.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
        //kill all nearby FnF turrets when activating main turret follow mode
        AbsorbNearbyFnFs(6000);
    }

    private void AbsorbNearbyFnFs(ushort radius = 1500)
    {
        foreach (GameNPC npc in Body.CurrentRegion.GetNPCsInRadius(Body, radius))
        {
            if (npc is not TurretPet || npc.Brain is not TurretFNFBrain || !npc.IsAlive)
                continue;

            if (Owner.IsControlledNPC(npc))
            {
                npc.Die(Owner);
                if(Owner is GamePlayer p) p.Out.SendMessage($"{this.Body.Name} absorbs the essence of {npc.Name}!", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
            }
        }
    }
}