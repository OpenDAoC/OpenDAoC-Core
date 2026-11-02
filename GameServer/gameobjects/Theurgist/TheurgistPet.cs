using DOL.Database;

namespace DOL.GS
{
    public class TheurgistPet : GameSummonedPet
    {
        public TheurgistPet(INpcTemplate npcTemplate) : base(npcTemplate) { }

        public override void Delete()
        {
            // Release the pet-limit slot before `base.Delete()` clears the brain chain, since the pet's
            // owner is resolved through its brain. `UpdatePetCount` ignores pets that no longer count,
            // so the effect-driven release and this one can't decrement twice.
            Owner?.UpdatePetCount(this, false);
            base.Delete();
        }

        protected override void BuildAmbientTexts()
        {
            base.BuildAmbientTexts();

            // Not each summoned pet will fire ambient sentences.
            if (ambientTexts.Count > 0)
            {
                foreach (DbMobXAmbientBehavior ambientText in ambientTexts)
                    ambientText.Chance /= 10;
            }
        }
    }
}
