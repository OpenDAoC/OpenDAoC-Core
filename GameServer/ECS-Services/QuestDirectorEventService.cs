namespace DOL.GS;

/// <summary>
/// A phase boundary for quest notifications raised by combat and world mutations.
/// Each posted job drains one player; different players may execute in parallel.
/// </summary>
public sealed class QuestDirectorEventService : GameServiceBase
{
    public static QuestDirectorEventService Instance { get; } = new();
    public override void Tick() => ProcessPostedActionsParallel();
}
