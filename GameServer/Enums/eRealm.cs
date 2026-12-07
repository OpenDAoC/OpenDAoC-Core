namespace DOL.GS
{
    public enum eRealm : byte
    {
        None = 0,
        Albion = 1,
        Midgard = 2,
        Hibernia = 3,
        Door = 6,
    }

    public static class RealmRange
    {
        public const eRealm First = eRealm.None;
        public const eRealm FirstPlayer = eRealm.Albion;
        public const eRealm LastPlayer = eRealm.Hibernia;
        public const eRealm Last = eRealm.Hibernia;
    }
}
