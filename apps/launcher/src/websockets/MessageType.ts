/**
 * Two kinds of number share this enum.
 *
 * Wire types are BTWebSocketMessageType on the server and arrive numerically on
 * the SignalR `ServerMessage` channel, so they have to match it exactly.
 *
 * The rest are tags this client invents: most pushes come in on named SignalR
 * methods, and signalRService wraps them in the same envelope so the router can
 * dispatch everything through one switch. A tag is only ever compared against
 * itself — nothing puts it on the wire.
 *
 * Both used to be drawn from one numeric space that only the server allocates
 * into, which is a collision waiting for whichever side moves next: a tag sat
 * on 26 until the server, counting up from 25 and unable to see this file, gave
 * a wire type the same number. So they are split. Wire types keep the server's
 * numbers, tags live at 1000+, and the server can allocate upward for as long
 * as it likes without meeting one. A new tag goes at the bottom, not into a gap
 * in the server's range.
 *
 * The two sides of the split are only as separate as the next person keeps
 * them. Numbering a tag 28 because it looks free is the same mistake again.
 */
export enum MessageType {
  Login = 1,
  PlayerInspect = 2,
  MarketResults = 3,
  OpenWindow = 4,
  UpdateInventory = 5,
  ClientState = 6,
  UpdateQuestProgress = 7,
  RefetchQuests = 8,
  OpenLink = 9,
  PartialInventoryUpdate = 10,
  AllMapObjects = 11,
  UpdateMapObjects = 12,
  PlayerInfo = 13,
  EntityInfluences = 14,
  CurrentCraftQueue = 16,
  SpecSwap = 17,
  AccountHomeUpdate = 18,
  QueueStateUpdate = 22,
  LootRollUpdate = 23,
  PlayerMoneyWeight = 25,
  ScoutReportUpdate = 26,
  CharacterSheet = 27,
  GroupJoinRequest = 50,
  EnhanceRequestUpdate = 51,

  /**
   * Outbound only, and only to be ignored: the legacy client protocol's
   * heartbeat. Nothing dispatches on it, so it cannot be mistaken for a push.
   */
  Ping = 99,

  // Local tags. Nothing below is a number the server knows or could send.
  ChatMessage = 1001,
  BTChatTab = 1002,
  CommandCenterMessage = 1003,
  RefetchExplorationPolygons = 1004,
  FloatingUiEvent = 1005,
  ActiveWeaponSlot = 1006,
  CloseWindow = 1007,
}
