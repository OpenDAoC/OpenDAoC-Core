using DOL.Database;

namespace DOL.GS.Bots
{
    public partial class BotPlayer
    {
        internal DbInventoryItem FindInstrument(int requirement)
        {
            DbInventoryItem equipped = Inventory.GetItem(eInventorySlot.DistanceWeapon);
            if (MatchesInstrument(equipped, requirement))
                return equipped;
            for (int slot = (int) eInventorySlot.FirstBackpack; slot <= (int) eInventorySlot.LastBackpack; slot++)
            {
                DbInventoryItem item = Inventory.GetItem((eInventorySlot) slot);
                if (MatchesInstrument(item, requirement))
                    return item;
            }
            return null;
        }

        private bool MatchesInstrument(DbInventoryItem item, int requirement) => item != null
            && item.Object_Type == (int) eObjectType.Instrument && item.Condition > 0
            && (item.DPS_AF == requirement || item.DPS_AF == (int) eInstrumentType.Harp)
            && HasAbilityToUseItem(item.Template);

        // Only character creation/restore creates gear; the travel think only reads inventory.
        // Class speed songs require a drum, while a harp can play any instrument song.
        internal void EnsureTravelInstrument()
        {
            if ((CharacterClass.ID != (int) eCharacterClass.Bard && CharacterClass.ID != (int) eCharacterClass.Minstrel)
                || FindInstrument((int) eInstrumentType.Drum) != null)
                return;
            eInventorySlot slot = Inventory.GetItem(eInventorySlot.DistanceWeapon) == null
                ? eInventorySlot.DistanceWeapon
                : Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (slot == eInventorySlot.Invalid)
                return;

            DbItemUnique drum = new()
            {
                Name = "Travel drum", Model = 228, Object_Type = (int) eObjectType.Instrument,
                Item_Type = (int) eInventorySlot.DistanceWeapon, DPS_AF = (int) eInstrumentType.Drum, SPD_ABS = 30, Hand = 1,
                Realm = (int) Realm, Level = 1, Quality = 100, Condition = 50000, MaxCondition = 50000,
                Durability = 50000, MaxDurability = 50000, MaxCount = 1, Weight = 10,
                IsTradable = false, AllowAdd = true, Price = 1
            };
            if (GameServer.Database.AddObject(drum))
                Inventory.AddItem(slot, GameInventoryItem.Create(drum));
        }
    }
}
