using DOL.GS.PacketHandler;

namespace DOL.GS.Housing
{
    public static class HousingHookpointRules
    {
        public static eMerchantWindowType GetStoreType(uint position)
        {
            switch (position)
            {
                case 0:
                    return eMerchantWindowType.HousingBindstoneHookpoint;
                case >= 8 and <= 10:
                    return eMerchantWindowType.HousingCraftingHookpoint;
                case >= 16 and <= 21:
                    return eMerchantWindowType.HousingNPCHookpoint;
                case >= 24 and <= 31:
                    return eMerchantWindowType.HousingVaultHookpoint;
                default:
                    return (eMerchantWindowType)0xFF;
            }
        }

        public static bool IsItemAllowed(eMerchantWindowType storeType, int objectType)
        {
            return storeType switch
            {
                eMerchantWindowType.HousingBindstoneHookpoint => objectType == (int)eObjectType.HouseBindstone,
                eMerchantWindowType.HousingCraftingHookpoint => objectType == (int)eObjectType.HouseInteriorObject,
                eMerchantWindowType.HousingNPCHookpoint => objectType == (int)eObjectType.HouseNPC,
                eMerchantWindowType.HousingVaultHookpoint => objectType == (int)eObjectType.HouseVault,
                _ => false
            };
        }
    }
}
