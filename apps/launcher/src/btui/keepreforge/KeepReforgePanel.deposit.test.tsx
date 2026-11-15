import {
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { beforeEach, expect, it, vi } from "vitest";
import { httpGet, httpPost } from "../../http/http";
import { KeepReforgeOrderStatus } from "../api/keepReforge";
import KeepReforgePanel from "./KeepReforgePanel";
import { MOCK_STATE } from "./mockState";

vi.mock("../../http/http", () => ({
  httpGet: vi.fn(),
  httpPost: vi.fn(),
  isCefInGame: false,
  isTauri: false,
  isBTUIRuntime: false,
  isCompanionWindow: false,
  isLauncherCefMode: false,
  isInExecutable: () => false,
  setLauncherBtuiPresentation: vi.fn(),
}));
vi.mock("../components/PlayerInfoProvider", () => ({
  usePlayerRealm: () => 2,
  usePlayerInfo: () => ({ playerInfo: { classId: 24 } }),
}));
vi.mock("./KeepReforgeAppearance", () => ({ default: () => null }));

beforeEach(() => {
  vi.mocked(httpGet).mockResolvedValue({
    ...MOCK_STATE,
    keep: { ...MOCK_STATE.keep, isExposed: true },
    carriedResources: {
      albion: 10,
      midgard: 5,
      hibernia: 5,
      veilDust: 5,
      total: 25,
    },
    orders: [
      {
        ...MOCK_STATE.orders[0],
        status: KeepReforgeOrderStatus.InProgress,
        statusName: "InProgress",
        secondsRemaining: 7200,
        canDeposit: true,
        canEditStats: false,
        timerVersion: "638900000000000000",
      },
    ],
  });
});

it("opening or cancelling Add Resources sends no deposit; confirming sends selected amounts and the timer version once", async () => {
  render(<KeepReforgePanel />);
  await waitFor(() => expect(httpGet).toHaveBeenCalled());
  fireEvent.click(screen.getByRole("tab", { name: "Items in Forge" }));
  const add = await screen.findByRole("button", { name: "Add Resources" });
  await waitFor(() => expect(add).toBeEnabled());
  fireEvent.click(add);
  expect(await screen.findByRole("dialog")).toBeInTheDocument();
  expect(httpPost).not.toHaveBeenCalled();
  fireEvent.click(
    within(screen.getByRole("dialog")).getByRole("button", {
      name: "Cancel",
    }),
  );
  expect(httpPost).not.toHaveBeenCalled();
  fireEvent.click(add);
  fireEvent.change(screen.getByRole("spinbutton", { name: "Avalon Herbs" }), {
    target: { value: "2" },
  });
  let finish: (value: unknown) => void = () => {};
  vi.mocked(httpPost).mockImplementation(
    () =>
      new Promise((resolve) => {
        finish = resolve;
      }),
  );
  const confirm = screen.getByRole("button", { name: "Confirm Deposit" });
  fireEvent.click(confirm);
  fireEvent.click(confirm);
  expect(httpPost).toHaveBeenCalledTimes(1);
  expect(httpPost).toHaveBeenCalledWith("keep-reforge/deposit", {
    orderId: MOCK_STATE.orders[0].orderId,
    resources: { albion: 2, midgard: 0, hibernia: 0 },
    timerVersion: "638900000000000000",
  });
  finish({ success: true });
  await waitFor(() =>
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument(),
  );
});
