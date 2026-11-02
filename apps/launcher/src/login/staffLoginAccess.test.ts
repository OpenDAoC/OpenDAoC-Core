import { describe, expect, it } from "vitest";
import { readPrivilegeInfo } from "./useLoginActions";

describe("staff login bypass", () => {
  it("retains the account flag when token claims supply the privilege", () => {
    const token = `header.${btoa(JSON.stringify({ privLevel: 1 }))}.signature`;
    expect(readPrivilegeInfo({ token, bypassStaffLogin: true })).toEqual({
      privLevel: 1,
      isGm: undefined,
      bypassStaffLogin: true,
    });
  });

  it("preserves an explicit revocation in a session response", () => {
    expect(
      readPrivilegeInfo({ privLevel: 1, bypassStaffLogin: false })
        ?.bypassStaffLogin,
    ).toBe(false);
  });

  it("does not grant a bypass for missing or non-boolean flags", () => {
    expect(
      readPrivilegeInfo({ privLevel: 1 })?.bypassStaffLogin,
    ).toBeUndefined();
    expect(
      readPrivilegeInfo({ privLevel: 1, bypassStaffLogin: "true" })
        ?.bypassStaffLogin,
    ).toBeUndefined();
  });
});
