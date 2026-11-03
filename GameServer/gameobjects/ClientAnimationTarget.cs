using DOL.AI.Brain;

namespace DOL.GS;

/// <summary>
/// Invisible defender that supplies a valid object ID for client combat animations.
/// </summary>
internal sealed class ClientAnimationTarget : GameNPC
{
    private const ushort InvisibleNpcModel = 667; // Invisible NPC model ID

    public ClientAnimationTarget() : base(new BlankBrain())
    {
        Name = "ClientAnimationTarget";
        LootListID = Name;
        Model = InvisibleNpcModel;
        Realm = eRealm.None;
        Flags = eFlags.PEACE | eFlags.CANTTARGET | eFlags.DONTSHOWNAME | eFlags.FLYING;
        MaxSpeedBase = 0;
        SaveInDB = false;
    }

    public override bool IsVisibleToPlayers => false;

    protected override void BuildAmbientTexts() { }

    public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
    {
        // This object only supplies a valid defender ID to clients.
    }

    public override void TakeDamage(AttackData ad)
    {
        // This object only supplies a valid defender ID to clients.
    }

    public override void Die(GameObject killer)
    {
        // Never enter the normal death/reaper path.
    }

    public override void ProcessDeath(GameObject killer, PerformanceMeasurer performanceMeasurer)
    {
        // Never enter the normal NPC death path.
    }
}
