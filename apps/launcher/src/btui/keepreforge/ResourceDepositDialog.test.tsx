import { fireEvent, render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import ResourceDepositDialog from "./ResourceDepositDialog";
import { MOCK_STATE } from "./mockState";

function show(secondsRemaining = 7200) {
  const onConfirm = vi.fn();
  const onCancel = vi.fn();
  render(
    <ResourceDepositDialog
      order={{ ...MOCK_STATE.orders[0], secondsRemaining }}
      carried={{ albion: 10, midgard: 5, hibernia: 5 }}
      busy={false}
      error=""
      onConfirm={onConfirm}
      onCancel={onCancel}
    />,
  );
  return { onConfirm, onCancel };
}

describe("resource deposit selection", () => {
  it("starts at zero, previews time and submits only the selected amounts", () => {
    const { onConfirm } = show();
    expect(
      screen.getByRole("button", { name: "Confirm Deposit" }),
    ).toBeDisabled();
    fireEvent.change(screen.getByRole("spinbutton", { name: "Avalon Herbs" }), {
      target: { value: "2" },
    });
    expect(screen.getByRole("status")).toHaveTextContent(
      "Spend 2 resources to reduce the timer by up to 30 minutes.",
    );
    expect(onConfirm).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole("button", { name: "Confirm Deposit" }));
    expect(onConfirm).toHaveBeenCalledWith({
      albion: 2,
      midgard: 0,
      hibernia: 0,
    });
  });

  it("cancel never submits resources", () => {
    const { onConfirm, onCancel } = show();
    fireEvent.change(screen.getByRole("spinbutton", { name: "Runic Ore" }), {
      target: { value: "2" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Cancel" }));
    expect(onCancel).toHaveBeenCalledOnce();
    expect(onConfirm).not.toHaveBeenCalled();
  });

  it.each(["-1", "1.5", "11"])(
    "rejects invalid or unavailable amounts: %s",
    (value) => {
      show();
      fireEvent.change(
        screen.getByRole("spinbutton", { name: "Avalon Herbs" }),
        { target: { value } },
      );
      expect(
        screen.getByRole("button", { name: "Confirm Deposit" }),
      ).toBeDisabled();
    },
  );

  it("prevents overpayment across resource types and previews a partial final interval", () => {
    show(1200);
    fireEvent.change(screen.getByRole("spinbutton", { name: "Avalon Herbs" }), {
      target: { value: "2" },
    });
    expect(screen.getByRole("status")).toHaveTextContent("up to 20 minutes");
    expect(
      screen.getByRole("button", { name: "Confirm Deposit" }),
    ).toBeEnabled();
    fireEvent.change(screen.getByRole("spinbutton", { name: "Runic Ore" }), {
      target: { value: "1" },
    });
    expect(
      screen.getByRole("button", { name: "Confirm Deposit" }),
    ).toBeDisabled();
  });
});
