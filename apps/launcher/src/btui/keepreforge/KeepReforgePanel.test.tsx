import {
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { eProperty } from "../../util";
import {
  getKeepReforgeState,
  previewKeepReforge,
  previewKeepReforgeOrder,
} from "../api/keepReforge";
import { MOCK_STATE } from "./mockState";
import KeepReforgePanel from "./KeepReforgePanel";

vi.mock("../components/PlayerInfoProvider", () => ({
  usePlayerRealm: () => 2,
  usePlayerInfo: () => ({ playerInfo: { classId: 24 } }),
}));
vi.mock("./KeepReforgeAppearance", () => ({ default: () => null }));
vi.mock("../api/keepReforge", async (importOriginal) => ({
  ...(await importOriginal<typeof import("../api/keepReforge")>()),
  getKeepReforgeState: vi.fn(),
  previewKeepReforge: vi.fn().mockResolvedValue({ success: true }),
  previewKeepReforgeOrder: vi.fn().mockResolvedValue({ success: true }),
}));
// Keep the panel/API wiring real, with a native select for deterministic choices.
vi.mock("../design-system", async (importOriginal) => ({
  ...(await importOriginal<typeof import("../design-system")>()),
  BTSelect: ({ ariaLabel, options, value, onChange, disabled }: any) => (
    <select
      aria-label={ariaLabel}
      value={value}
      disabled={disabled}
      onChange={(event) => onChange(Number(event.target.value))}
    >
      {options.map((option: any) => (
        <option key={option.value} value={option.value}>
          {option.label}
        </option>
      ))}
    </select>
  ),
}));
const item = {
  objectId: "axe",
  name: "Test Axe",
  level: 50,
  utility: 50,
  count: 1,
  bonus1Type: eProperty.Strength,
  bonus1: 30,
  bonus2Type: eProperty.AllMeleeWeaponSkills,
  bonus2: 2,
};
const values = () => screen.getAllByRole("spinbutton", { name: "Stat value" });
const selects = () => screen.getAllByRole("combobox", { name: "Stat" });

beforeEach(() => {
  window.history.replaceState(null, "", "/");
  vi.mocked(getKeepReforgeState).mockResolvedValue({
    ...MOCK_STATE,
    items: [item] as never,
    orders: [],
  });
});

describe("KeepReforgePanel stat choices", () => {
  it("filters the actual picker by class and prevents typing above the original +2", async () => {
    render(<KeepReforgePanel />);
    await waitFor(() => expect(values()).toHaveLength(2));
    const options = within(selects()[0])
      .getAllByRole("option")
      .map((o) => Number((o as HTMLOptionElement).value));
    expect(options).toContain(eProperty.Charisma);
    expect(options).toContain(eProperty.Skill_Axe);
    expect(options).not.toContain(eProperty.Empathy);
    expect(options).not.toContain(eProperty.Skill_Left_Axe);
    expect(options).not.toContain(eProperty.AllMagicSkills);
    expect(values()[1]).toHaveAttribute("max", "2");
    fireEvent.change(values()[1], { target: { value: "3" } });
    expect(values()[1]).toHaveValue(2);
    fireEvent.change(values()[1], { target: { value: "1" } });
    fireEvent.click(screen.getByRole("button", { name: "Check" }));
    await waitFor(() =>
      expect(previewKeepReforge).toHaveBeenCalledWith("axe", [
        { property: eProperty.Strength, value: 30, locked: false },
        { property: eProperty.AllMeleeWeaponSkills, value: 1, locked: false },
      ]),
    );
  });

  it("clamps a property change and leaves restricted lines removable", async () => {
    render(<KeepReforgePanel />);
    await waitFor(() => expect(values()).toHaveLength(2));
    fireEvent.click(screen.getAllByRole("button", { name: "Remove stat" })[1]);
    fireEvent.change(selects()[0], {
      target: { value: String(eProperty.AllMeleeWeaponSkills) },
    });
    expect(values()[0]).toHaveValue(2);
    fireEvent.click(screen.getByRole("button", { name: "Remove stat" }));
    expect(screen.queryByRole("spinbutton")).not.toBeInTheDocument();
  });

  it("keeps a foreign original bonus labelled and replaceable", async () => {
    vi.mocked(getKeepReforgeState).mockResolvedValue({
      ...MOCK_STATE,
      orders: [],
      items: [{ ...item, bonus2Type: eProperty.Empathy, bonus2: 10 }] as never,
    });
    render(<KeepReforgePanel />);
    await waitFor(() => expect(values()).toHaveLength(2));
    expect(
      within(selects()[1]).getByRole("option", { name: "Empathy" }),
    ).toBeInTheDocument();
    expect(
      within(selects()[0]).queryByRole("option", { name: "Empathy" }),
    ).not.toBeInTheDocument();
    fireEvent.change(selects()[1], {
      target: { value: String(eProperty.Charisma) },
    });
    expect(
      within(selects()[1]).queryByRole("option", { name: "Empathy" }),
    ).not.toBeInTheDocument();
  });

  it("uses escrow originals, not a reduced saved plan, when editing an order", async () => {
    vi.mocked(getKeepReforgeState).mockResolvedValue({
      ...MOCK_STATE,
      items: [],
      orders: [
        {
          ...MOCK_STATE.orders[0],
          orderId: "order",
          canEditStats: true,
          stats: [
            {
              property: eProperty.AllMeleeWeaponSkills,
              value: 1,
              locked: true,
            },
          ],
          originalStats: [
            { property: eProperty.Strength, value: 30 },
            { property: eProperty.AllMeleeWeaponSkills, value: 2 },
          ],
        },
      ],
    });
    render(<KeepReforgePanel />);
    await waitFor(() => expect(values()).toHaveLength(1));
    expect(values()[0]).toHaveAttribute("max", "2");
    expect(values()[0]).not.toBeDisabled();
    fireEvent.change(values()[0], { target: { value: "9" } });
    expect(values()[0]).toHaveValue(2);
    fireEvent.click(screen.getByRole("button", { name: "Check" }));
    await waitFor(() =>
      expect(previewKeepReforgeOrder).toHaveBeenCalledWith("order", [
        { property: eProperty.AllMeleeWeaponSkills, value: 2, locked: false },
      ]),
    );
  });
});
