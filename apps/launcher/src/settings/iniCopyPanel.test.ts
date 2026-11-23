import { describe, expect, it } from "vitest";

import {
  alreadySame,
  describeCopyResult,
  listNames,
  sectionLabels,
  settingChoices,
  type IniCopyResult,
} from "./iniCopyPanel";

const result = (over: Partial<IniCopyResult> = {}): IniCopyResult => ({
  backupId: "x",
  copied: [{ name: "Scout", sections: ["Panels", "Chat"] }],
  failed: [],
  missing: [],
  liveCharacter: null,
  liveApplied: false,
  waitsForLogout: [],
  sourceFromLastLogout: false,
  ...over,
});

describe("copy settings helpers", () => {
  it("groups INI sections under names players know, and lists the rest", () => {
    const choices = settingChoices([
      "Panels",
      "Quickbar",
      "Quickbar2",
      "Chat",
      "Weird",
    ]);
    expect(choices.map((c) => c.label)).toEqual([
      "Window positions",
      "Chat windows",
      "Quickbars",
      "Weird",
    ]);
    expect(choices.find((c) => c.id === "quickbars")?.sections).toEqual([
      "Quickbar",
      "Quickbar2",
    ]);
    expect(sectionLabels(["Panels", "TemporaryHide", "Chat"])).toEqual([
      "Window positions",
      "Chat windows",
    ]);
  });

  it("marks a target that already matches the source", () => {
    const source = { panels: "a", chat: "b" };
    expect(
      alreadySame({ panels: "a", chat: "b" }, source, ["Panels", "Chat"]),
    ).toBe(true);
    expect(
      alreadySame({ panels: "a", chat: "c" }, source, ["Panels", "Chat"]),
    ).toBe(false);
    expect(alreadySame({ panels: "a" }, source, ["Panels", "Macros"])).toBe(
      true,
    );
    expect(alreadySame({ panels: "a" }, source, [])).toBe(false);
  });

  it("says what happened, including to the logged-in character", () => {
    expect(listNames(["A", "B", "C"])).toBe("A, B and C");
    const lines = describeCopyResult(
      result({
        copied: [
          { name: "Scout", sections: ["Panels", "Chat"] },
          { name: "Hero", sections: ["Panels", "Chat"] },
        ],
        failed: [
          { name: "Mage", error: "No settings file yet: log in once first." },
        ],
        missing: ["Macros"],
        liveCharacter: "Hero",
        liveApplied: true,
        waitsForLogout: ["Panels", "Chat"],
      }),
      "Tank",
    );
    expect(lines.map((l) => l.text)).toEqual([
      "Copied window positions and chat windows from Tank to Scout and Hero.",
      "Mage: No settings file yet: log in once first.",
      "Tank has no Macros settings, so those were left as they were.",
      "Hero is using the new settings now. Chat windows finish when Hero logs out; until then, changes you make to them in game are replaced.",
    ]);
    expect(
      describeCopyResult(
        result({
          copied: [{ name: "Hero", sections: ["Panels"] }],
          liveCharacter: "Hero",
        }),
        "Tank",
      )[1]?.text,
    ).toMatch(/takes effect at their next login/);
  });
});
