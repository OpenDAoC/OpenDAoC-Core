using DOL.AI.Brain;
using DOL.GS;

namespace DOL.GS
{
    public class Alina : GameNPC
    {
        private bool _werewolf;

        public override bool AddToWorld()
        {
            AlinaModelBrain sBrain = new AlinaModelBrain();
            SetOwnBrain(sBrain);
            return base.AddToWorld();
        }

        public void SetWerewolfForm(bool werewolf)
        {
            if (_werewolf == werewolf)
                return;

            _werewolf = werewolf;

            if (werewolf)
            {
                Model = 395;
                Name = "Noble Werewolf Alina";
                Level = 22;
                Realm = eRealm.None;
                EquipmentTemplateID = null;
                Inventory = null;
            }
            else
            {
                Model = 220;
                Name = "Alina";
                Level = 19;
                Realm = eRealm.Midgard;
                LoadEquipmentTemplateFromDatabase("Alina");
            }

            BroadcastLivingEquipmentUpdate();
        }
    }
}

namespace DOL.AI.Brain
{
    public class AlinaModelBrain : StandardMobBrain
    {
        public override void Think()
        {
            if (!Body.InCombat)
                ((Alina)Body).SetWerewolfForm(Body.CurrentRegion.IsNightTime);

            base.Think();
        }
    }
}
