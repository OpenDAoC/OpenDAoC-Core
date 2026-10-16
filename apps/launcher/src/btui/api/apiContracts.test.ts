import { beforeEach, describe, expect, it, vi } from "vitest";

const { httpGet, httpPost } = vi.hoisted(() => ({
  httpGet: vi.fn(),
  httpPost: vi.fn(),
}));
vi.mock("../../http/http", () => ({ httpGet, httpPost }));

import { toggleBtuiMenuOnLogin } from "./btuiMenu";
import { submitFeedback } from "./feedback";
import {
  addGmNpcAbility,
  getGmNpc,
  getSelectedGmNpc,
  removeGmNpcAbility,
  searchGmNpcAbilities,
} from "./gmNpc";
import {
  getGroupWindow,
  inviteGroupCandidate,
  removeGroupLfgFlags,
  replaceGroupLfgFlags,
  setGroupVisibility,
} from "./group";
import {
  changeGuildMemberRank,
  createGuildEvent,
  deleteGuildEvent,
  getGuildWindowSnapshot,
  inviteGuildMember,
  removeGuildMember,
  removeGuildPinnedMessage,
  respondToGuildEvent,
  updateGuildEvent,
  updateGuildRank,
  upsertGuildPinnedMessage,
} from "./guild";
import {
  clearPatternVisualPreview,
  equipItem,
  getInventoryItems,
  getPatternPreview,
  getVaultItems,
  moveItemFromInventory,
  salvageItems,
  sellItems,
  toggleItemLock,
  useItem,
} from "./inventory";
import {
  cancelKeepReforge,
  createKeepReforge,
  depositKeepReforgeMaterials,
  depositKeepReforgeStorage,
  getKeepReforgeState,
  startKeepReforge,
} from "./keepReforge";
import {
  buyMerchantItem,
  getCurrentMerchantWindow,
  getMerchantBuybackItems,
} from "./merchant";
import {
  abandonQuest,
  changeCraftSkill,
  chooseLootRoll,
  getPlayerInfo,
  requestDynamicMapUpdate,
  takeLootChestItem,
} from "./player";
import { toggleScoutWindowAutoOpen } from "./scoutReport";
import { toggleTips } from "./tips";

describe("BTUI API request contracts", () => {
  beforeEach(() => {
    httpGet.mockReset().mockResolvedValue({});
    httpPost.mockReset().mockResolvedValue({});
  });

  it("keeps simple settings and player routes stable", async () => {
    await toggleBtuiMenuOnLogin(true);
    expect(httpPost).toHaveBeenLastCalledWith("toggle-btui-menu", {
      btuiMenuEnabled: true,
    });
    await toggleTips(false);
    expect(httpPost).toHaveBeenLastCalledWith("toggle-tips", {
      tipsEnabled: false,
    });
    await toggleScoutWindowAutoOpen(false);
    expect(httpPost).toHaveBeenLastCalledWith("toggle-scout-window", {
      autoOpen: false,
    });
    await getPlayerInfo();
    expect(httpGet).toHaveBeenLastCalledWith("player-info");
    await changeCraftSkill("Alchemy" as never);
    expect(httpPost).toHaveBeenLastCalledWith("choose-craft-skill", {
      craftSkill: "Alchemy",
    });
    await requestDynamicMapUpdate(true);
    expect(httpPost).toHaveBeenLastCalledWith("map/request-dynamic", {
      includeMapObjects: true,
    });
  });

  it("preserves inventory paths and mutation bodies", async () => {
    await getInventoryItems(false);
    expect(httpGet).toHaveBeenLastCalledWith("inventory");
    await getInventoryItems(true);
    expect(httpGet).toHaveBeenLastCalledWith("inventory?includeVault=true");
    await getVaultItems("account vault");
    expect(httpGet).toHaveBeenLastCalledWith(
      "inventory/vault?type=account%20vault",
    );
    await salvageItems(["a", "b"]);
    expect(httpPost).toHaveBeenLastCalledWith("salvage-items", {
      objectIds: ["a", "b"],
    });
    await toggleItemLock(["a"]);
    expect(httpPost).toHaveBeenLastCalledWith("toggle-lock", {
      objectIds: ["a"],
    });
    await sellItems(["a"]);
    expect(httpPost).toHaveBeenLastCalledWith("sell-items", {
      objectIds: ["a"],
    });
    await equipItem("a");
    expect(httpPost).toHaveBeenLastCalledWith("equip-item", { objectId: "a" });
    await useItem("a");
    expect(httpPost).toHaveBeenLastCalledWith("use-item", { objectId: "a" });
    await moveItemFromInventory([{ objectId: "a", toSlot: 4 }] as never);
    expect(httpPost).toHaveBeenLastCalledWith("move-item-from-inventory", [
      { objectId: "a", toSlot: 4 },
    ]);
  });

  it("preserves merchant and group request contracts", async () => {
    await getCurrentMerchantWindow();
    expect(httpGet).toHaveBeenLastCalledWith("merchant/current");
    await buyMerchantItem(
      "merchant",
      {
        id_nb: "item",
        objectId: "object",
        page: 1,
        slot: 2,
        merchantSlot: 3,
      } as never,
      3,
      false,
    );
    expect(httpPost).toHaveBeenLastCalledWith("merchant/buy", {
      merchantId: "merchant",
      itemId: "item",
      objectId: "object",
      page: 1,
      slot: 2,
      merchantSlot: 3,
      count: 3,
    });
    await getMerchantBuybackItems("merchant");
    expect(httpGet).toHaveBeenLastCalledWith(
      "merchant/buyback-items?merchantId=merchant",
    );
    await getGroupWindow({ minLevel: 10, maxLevel: 20 });
    expect(httpGet).toHaveBeenLastCalledWith(
      "group/window?minLevel=10&maxLevel=20",
    );
    await replaceGroupLfgFlags(["character"], { character: "note" });
    expect(httpPost).toHaveBeenLastCalledWith("group/lfg-flags", {
      characterIds: ["character"],
      notesByCharacterId: { character: "note" },
    });
    await removeGroupLfgFlags(["character"]);
    await inviteGroupCandidate("character");
    await setGroupVisibility(true);
    expect(httpPost.mock.calls.slice(-3)).toEqual([
      ["group/lfg-flags/remove", { characterIds: ["character"] }],
      ["group/lfg-invite", { characterId: "character" }],
      ["group/visibility", { isPublic: true }],
    ]);
  });

  it("preserves GM NPC dynamic route contracts", async () => {
    await getSelectedGmNpc();
    expect(httpGet).toHaveBeenLastCalledWith("gm/npc/selected");
    await getGmNpc(42);
    expect(httpGet).toHaveBeenLastCalledWith("gm/npc/get?npcId=42");
    await searchGmNpcAbilities("spell", "heal");
    expect(httpGet).toHaveBeenLastCalledWith("gm/npc/spells/search?query=heal");
    await addGmNpcAbility(42, "style", 7);
    expect(httpPost).toHaveBeenLastCalledWith("gm/npc/styles/add", {
      npcId: 42,
      abilityId: 7,
    });
    await removeGmNpcAbility(42, "spell", 8);
    expect(httpPost).toHaveBeenLastCalledWith("gm/npc/spells/remove", {
      npcId: 42,
      abilityId: 8,
    });
  });

  it("preserves guild, quest, loot and reforge mutations", async () => {
    await getGuildWindowSnapshot();
    await upsertGuildPinnedMessage("pin");
    await removeGuildPinnedMessage();
    await createGuildEvent({ title: "Raid" } as never);
    await respondToGuildEvent("event", "accepted" as never);
    await changeGuildMemberRank("character", 2);
    await inviteGuildMember("Friend");
    expect(httpGet).toHaveBeenLastCalledWith("guild/window");
    expect(httpPost.mock.calls.slice(-6)).toEqual([
      ["guild/pins", { message: "pin" }],
      ["guild/pins/remove", {}],
      ["guild/events", { title: "Raid" }],
      ["guild/events/respond", { eventId: "event", response: "accepted" }],
      ["guild/members/rank", { characterId: "character", rankLevel: 2 }],
      ["guild/members/invite", { playerName: "Friend" }],
    ]);

    await removeGuildMember("character");
    await updateGuildEvent({ eventId: "event", title: "Raid" } as never);
    await deleteGuildEvent("event");
    await updateGuildRank(3, "Member", { GcHear: true });
    expect(httpPost.mock.calls.slice(-4)).toEqual([
      ["guild/members/remove", { characterId: "character" }],
      ["guild/events/update", { eventId: "event", title: "Raid" }],
      ["guild/events/delete", { eventId: "event" }],
      [
        "guild/ranks/update",
        { rankLevel: 3, title: "Member", rights: { GcHear: true } },
      ],
    ]);

    await abandonQuest(9);
    await takeLootChestItem("chest", "item");
    await chooseLootRoll("roll", "need" as never);
    await getKeepReforgeState();
    await createKeepReforge("item", []);
    await depositKeepReforgeMaterials("order");
    await depositKeepReforgeStorage("order");
    expect(httpPost).toHaveBeenLastCalledWith("keep-reforge/deposit-storage", {
      orderId: "order",
    });
    await startKeepReforge("order");
    await cancelKeepReforge("order");
    expect(httpGet).toHaveBeenLastCalledWith("keep-reforge/state");
  });

  it("preserves feedback and pattern bodies", async () => {
    await submitFeedback({ category: "Other", message: "hello" } as never);
    expect(httpPost).toHaveBeenLastCalledWith("feedback/report", {
      category: "Other",
      message: "hello",
    });
    await getPatternPreview("item", "pattern" as never);
    expect(httpPost).toHaveBeenLastCalledWith("patterns/preview", {
      patternObjectId: "item",
      targetObjectId: "pattern",
    });
    await clearPatternVisualPreview();
    expect(httpPost).toHaveBeenLastCalledWith(
      "patterns/clear-visual-preview",
      {},
    );
  });
});
