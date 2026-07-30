namespace DOL.GS
{
    /// <summary>
    /// Base class for NPCs that can be visually hidden without mutating their persisted flags or model.
    /// </summary>
    public abstract class HideableNpc : GameNPC
    {
        public const eFlags DEFAULT_HIDDEN_FLAGS = eFlags.CANTTARGET | eFlags.DONTSHOWNAME | eFlags.PEACE;

        private bool _hidden;
        private bool _suppressMask;

        public bool IsHidden => _hidden;
        protected virtual eFlags HiddenFlags => DEFAULT_HIDDEN_FLAGS;
        protected virtual ushort HiddenModel => 1;

        public override eFlags Flags => _hidden && !_suppressMask ? base.Flags | HiddenFlags : base.Flags;
        public override ushort Model => _hidden && !_suppressMask ? HiddenModel : base.Model;

        public void SetHidden(bool hidden)
        {
            if (_hidden == hidden)
                return;

            _hidden = hidden;

            if (ObjectState == eObjectState.Active)
                ClientService.CreateObjectForPlayers(this);
        }

        public override void SaveIntoDatabase()
        {
            _suppressMask = true;

            try
            {
                base.SaveIntoDatabase();
            }
            finally
            {
                _suppressMask = false;
            }
        }
    }
}
