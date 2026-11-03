using System;
using DOL.Events;
using DOL.GS;

namespace DOL.Events
{
    public class RealmRankUpEventArgs : EventArgs
    {
        public RealmRankUpEventArgs(string characterName, int newRealmLevel, int previousRealmLevel, long realmPoints, eRealm realm)
        {
            CharacterName = characterName;
            NewRealmLevel = newRealmLevel;
            PreviousRealmLevel = previousRealmLevel;
            RealmPoints = realmPoints;
            Realm = realm;
        }

        public string CharacterName { get; }
        public int NewRealmLevel { get; }
        public int PreviousRealmLevel { get; }
        public long RealmPoints { get; }
        public eRealm Realm { get; }
    }
}