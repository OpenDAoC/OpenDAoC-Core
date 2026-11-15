import { describe, expect, it } from "vitest";

import { eProperty } from "../../util";
import {
  type ReforgeBase,
  canReforgeLineTo,
  getReforgePropertyOptions,
  getReforgeEditorLineCap,
  getKeptReforgeLines,
  getReforgeLineCap,
  getReforgeLineMax,
  getReforgeLines,
  getReforgeUtilityBudget,
  getReforgedItemName,
  isReforgedItem,
} from "./reforgeRules";

// 15 Strength (10) + 5 Body (10) + 2 All Magic (10) + Melee Speed (no utility)
const base: ReforgeBase = {
  utility: 0,
  bonuses: [
    { type: eProperty.Strength, value: 15 },
    { type: eProperty.Resist_Body, value: 5 },
    { type: eProperty.AllMagicSkills, value: 2 },
    { type: eProperty.MeleeSpeed, value: 3 },
  ],
};

describe("reforgeRules", () => {
  it("keeps only the lines a keep forge accepts", () => {
    expect(getReforgeLines(base.bonuses).map((b) => b.type)).toEqual([
      eProperty.Strength,
      eProperty.Resist_Body,
      eProperty.AllMagicSkills,
    ]);
  });

  it("carries focus lines over instead of reforging them", () => {
    const staff = [
      { type: eProperty.AllFocusLevels, value: 50 },
      { type: eProperty.Focus_Fire, value: 50 },
      { type: eProperty.Intelligence, value: 15 },
    ];
    expect(getReforgeLines(staff).map((b) => b.type)).toEqual([
      eProperty.Intelligence,
    ]);
    expect(getKeptReforgeLines(staff).map((b) => b.type)).toEqual([
      eProperty.AllFocusLevels,
      eProperty.Focus_Fire,
    ]);
    expect(getKeptReforgeLines(base.bonuses)).toEqual([]);
  });

  it("budgets the larger of stored and stat utility", () => {
    expect(getReforgeUtilityBudget(base)).toBeCloseTo(30);
    expect(getReforgeUtilityBudget({ ...base, utility: 45 })).toBe(45);
  });

  it("only keeps all-skill lines the item already had", () => {
    expect(canReforgeLineTo(base, eProperty.AllMagicSkills)).toBe(true);
    expect(canReforgeLineTo(base, eProperty.AllSkills)).toBe(false);
    expect(canReforgeLineTo(base, eProperty.MeleeSpeed)).toBe(false);
  });

  it("caps a line by level, original all-skill value and remaining utility", () => {
    const others = [{ type: eProperty.Resist_Body, value: 5 }];
    // 30 budget - 10 for the resist leaves 20 utility: 30 Strength.
    expect(getReforgeLineMax(base, eProperty.Strength, 50, others)).toBe(30);
    // Level 10 caps a stat at 15 regardless of budget.
    expect(getReforgeLineMax(base, eProperty.Strength, 10, others)).toBe(15);
    // All Magic can't rise above the 2 it started with.
    expect(getReforgeLineMax(base, eProperty.AllMagicSkills, 50, [])).toBe(2);
    // Nothing left to spend.
    expect(
      getReforgeLineMax(base, eProperty.Resist_Heat, 50, [
        { type: eProperty.Strength, value: 45 },
      ]),
    ).toBe(0);
  });

  it("rounds stat caps half-to-even like the server", () => {
    expect(getReforgeLineCap(eProperty.Strength, 15)).toBe(22);
    expect(getReforgeLineCap(eProperty.Strength, 17)).toBe(26);
    expect(getReforgeLineCap(eProperty.Strength, 50)).toBe(75);
  });

  it("clamps a level of 0 to 1 like the server, defaulting only unknown levels", () => {
    expect(getReforgeLineCap(eProperty.Strength, 0)).toBe(3);
    expect(getReforgeLineCap(eProperty.Resist_Body, 0)).toBe(1);
    expect(getReforgeLineCap(eProperty.Strength, undefined)).toBe(75);
  });

  it("trusts the reforge flag and base, not the name", () => {
    expect(isReforgedItem({ reforged: true })).toBe(true);
    expect(isReforgedItem({ reforgeBase: base })).toBe(true);
    expect(isReforgedItem({})).toBe(false);
  });

  it("names reforged items the way the keep forge does", () => {
    expect(getReforgedItemName("Mithril Helm")).toBe("Reforged Mithril Helm");
    expect(getReforgedItemName("Reforged Mithril Helm")).toBe(
      "Reforged Mithril Helm",
    );
  });
});

describe("reforge picker eligibility", () => {
  const choices = (classId: number, realm: number, original = base) =>
    getReforgePropertyOptions(realm, classId, original).map((p) => p.name);

  it("offers Skald stats/skills without foreign mana stats or untrained skills", () => {
    const props = choices(24, 2);
    expect(props).toContain(eProperty.Charisma);
    expect(props).toContain(eProperty.Skill_Axe);
    expect(props).toContain(eProperty.Skill_Battlesongs);
    for (const prop of [
      eProperty.Empathy,
      eProperty.Intelligence,
      eProperty.Piety,
      eProperty.Skill_Left_Axe,
      eProperty.Skill_Mending,
      eProperty.Skill_Slashing,
    ])
      expect(props).not.toContain(prop);
  });

  it.each([
    [6, 1, eProperty.Piety],
    [47, 3, eProperty.Empathy],
    [7, 1, eProperty.Intelligence],
    [48, 3, eProperty.Charisma],
  ])("keeps class %i's casting stat", (classId, realm, stat) => {
    expect(choices(classId, realm)).toContain(stat);
    for (const other of [
      eProperty.Piety,
      eProperty.Empathy,
      eProperty.Intelligence,
      eProperty.Charisma,
    ])
      if (other !== stat) expect(choices(classId, realm)).not.toContain(other);
  });

  it("removes power/acuity for pure melee and acuity for archers", () => {
    expect(choices(22, 2)).not.toContain(eProperty.MaxMana);
    expect(choices(22, 2)).not.toContain(eProperty.Acuity);
    expect(choices(25, 2)).not.toContain(eProperty.Acuity);
    expect(choices(7, 1)).toContain(eProperty.Acuity);
    expect(choices(7, 1)).not.toContain(eProperty.Quickness);
  });

  it("offers capped all-skills only when useful and present on the original", () => {
    expect(choices(29, 2)).toContain(eProperty.AllMagicSkills);
    expect(choices(22, 2)).not.toContain(eProperty.AllMagicSkills);
    expect(choices(24, 2)).not.toContain(eProperty.AllMeleeWeaponSkills);
    expect(choices(29, 2, { utility: 50, bonuses: [] })).not.toContain(
      eProperty.AllMagicSkills,
    );
    expect(
      choices(24, 2, {
        utility: 50,
        bonuses: [{ type: eProperty.AllMeleeWeaponSkills, value: 2 }],
      }),
    ).toContain(eProperty.AllMeleeWeaponSkills);
    // All Dual Wield has its own server rules and may still be newly assigned.
    expect(choices(23, 2)).toContain(eProperty.AllDualWieldingSkills);
  });

  it("does not guess a class before player information arrives", () => {
    expect(choices(0, 2)).toContain(eProperty.Empathy);
    expect(choices(0, 2)).not.toContain(eProperty.Skill_Slashing);
  });

  it("caps aggregate restricted values without preventing reduction or removal", () => {
    const original = {
      utility: 50,
      bonuses: [{ type: eProperty.AllMeleeWeaponSkills, value: 2 }],
    };
    expect(
      getReforgeEditorLineCap(original, eProperty.AllMeleeWeaponSkills, 50),
    ).toBe(2);
    expect(
      getReforgeEditorLineCap(original, eProperty.AllMeleeWeaponSkills, 50, [
        { type: eProperty.AllMeleeWeaponSkills, value: 1 },
      ]),
    ).toBe(1);
    expect(
      getReforgeEditorLineCap(original, eProperty.AllMagicSkills, 50),
    ).toBe(0);
    expect(getReforgeEditorLineCap(original, eProperty.Strength, 10)).toBe(15);
  });
});
