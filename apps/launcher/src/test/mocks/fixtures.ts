export const TEST_TOKEN = "launcher-test-token";

export const launcherScenarios = {
  authenticatedPlayer: {
    name: "Test Hero",
    realm: 1,
    level: 50,
    classId: 2,
    className: "Armsman",
    isValid: true,
    craftSkill: "BasicCraft",
    craftSkills: [],
    regionName: "Camelot Hills",
    zoneName: "Cotswold",
    zoneId: 1,
    allCharactersInfo: [],
  },
  playerOffline: {
    accountName: "testaccount",
    player: null,
  },
  emptyInventory: {
    items: [],
    capacity: 40,
  },
} as const;
