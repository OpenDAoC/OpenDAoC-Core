using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>
    /// One objective a realm can pursue. A definition only describes the objective and says whether
    /// it could still be won; what counts as taking part and what wins it are reported to
    /// <see cref="RealmObjectiveService"/> by the hooks of the category the definition belongs to.
    /// </summary>
    public interface IRealmObjectiveDefinition
    {
        RealmObjectiveOption Option { get; }

        ERealmObjectiveCategory Category { get; }

        /// <summary>Player facing name, the same for every realm.</summary>
        string Name { get; }

        /// <summary>What has to happen for it to be won and what counts as taking part.</summary>
        string Description { get; }

        /// <summary>The objective's share of the category's full reward, 0.5 for half.</summary>
        double ValueFraction { get; }

        /// <summary>
        /// Told to a player the first time they take part, or null for an objective won by the very
        /// deed that credits them, where the reward itself says it all.
        /// </summary>
        string ParticipationMessage { get; }

        /// <summary>
        /// False once the realm already has what the objective asks for. Only checked when an
        /// objective is started or promoted: a vote may name one that is not possible today.
        /// </summary>
        bool IsPossible(eRealm realm);
    }

    /// <summary>Every objective of one category, in the order the launcher lists them.</summary>
    public interface IRealmObjectiveCatalog
    {
        ERealmObjectiveCategory Category { get; }

        IReadOnlyList<IRealmObjectiveDefinition> Definitions { get; }

        bool TryGetDefinition(RealmObjectiveOption option, out IRealmObjectiveDefinition definition);
    }
}
