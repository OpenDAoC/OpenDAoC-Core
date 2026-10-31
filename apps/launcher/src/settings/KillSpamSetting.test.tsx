import {
  act,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { KillSpamSetting } from "./KillSpamSetting";
import { httpGet, httpPost } from "../http/http";

vi.mock("../http/http", () => ({ httpGet: vi.fn(), httpPost: vi.fn() }));
vi.mock("./refresh", async () => {
  const { useEffect } = await import("react");
  return {
    useSettingsRefresh: (refresh: () => void) =>
      useEffect(() => {
        refresh();
        window.addEventListener("focus", refresh);
        return () => window.removeEventListener("focus", refresh);
      }, [refresh]),
  };
});
vi.mock("./skin", () => ({
  SettingRow: ({ title, control }: any) => (
    <div>
      {title}
      {control}
    </div>
  ),
  SettingsText: ({ children }: any) => <div role="status">{children}</div>,
  SettingsSelect: ({ value, options, onChange, ariaLabel }: any) => (
    <select
      aria-label={ariaLabel}
      value={value}
      onChange={(e) => onChange(e.target.value)}
    >
      {options.map((o: any) => (
        <option key={o.value} value={o.value}>
          {o.label}
        </option>
      ))}
    </select>
  ),
}));

describe("account frontier kill spam", () => {
  beforeEach(() => vi.resetAllMocks());

  it("loads the account setting and saves every mode to the server", async () => {
    vi.mocked(httpGet).mockResolvedValue({ success: true, mode: "global" });
    vi.mocked(httpPost).mockImplementation(async (_path, body: any) => ({
      success: true,
      mode: body.mode,
    }));
    render(<KillSpamSetting />);
    const select = screen.getByLabelText("Frontier kill spam");
    await waitFor(() => expect(select).toBeEnabled());
    for (const mode of ["pvp", "zone", "off", "global"]) {
      fireEvent.change(select, { target: { value: mode } });
      await waitFor(() => expect(select).toHaveValue(mode));
      expect(httpPost).toHaveBeenLastCalledWith("account/killspam", { mode });
      await waitFor(() => expect(select).toBeEnabled());
    }
  });

  it("keeps the saved value and shows an error when saving fails", async () => {
    vi.mocked(httpGet).mockResolvedValue({ success: true, mode: "pvp" });
    vi.mocked(httpPost).mockResolvedValue({
      success: false,
      error: "Save failed",
    });
    render(<KillSpamSetting />);
    const select = screen.getByLabelText("Frontier kill spam");
    await waitFor(() => expect(select).toBeEnabled());
    fireEvent.change(select, { target: { value: "off" } });
    expect(await screen.findByRole("status")).toHaveTextContent("Save failed");
    expect(select).toHaveValue("pvp");
  });

  it("reloads command changes when settings regain focus", async () => {
    vi.mocked(httpGet)
      .mockResolvedValueOnce({ success: true, mode: "global" })
      .mockResolvedValueOnce({ success: true, mode: "off" });
    render(<KillSpamSetting />);
    const select = screen.getByLabelText("Frontier kill spam");
    await waitFor(() => expect(select).toBeEnabled());
    act(() => window.dispatchEvent(new Event("focus")));
    await waitFor(() => expect(select).toHaveValue("off"));
  });

  it("does not allow saving when the account setting failed to load", async () => {
    vi.mocked(httpGet).mockRejectedValue(new Error("Offline"));
    render(<KillSpamSetting />);
    expect(await screen.findByRole("status")).toHaveTextContent(
      "Could not load",
    );
    expect(screen.getByLabelText("Frontier kill spam")).toBeDisabled();
    expect(httpPost).not.toHaveBeenCalled();
  });
});
