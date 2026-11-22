import { describe, expect, it } from "vitest";
import {
  normalizeQueueSnapshot,
  queueSnapshotAllowsGameLogin,
} from "./useLoginActions";

const readyPayload = (extra: Record<string, unknown>) => ({
  queueEnabled: true,
  inQueue: false,
  readyToEnter: true,
  position: 0,
  ...extra,
});

describe("queue grant timing", () => {
  it("accepts a fresh grant even when this PC's clock is ahead of the server", () => {
    // The server's expiry looks ten minutes in the past by the local clock.
    const grantExpiresAtUtc = new Date(Date.now() - 10 * 60_000).toISOString();
    const snapshot = normalizeQueueSnapshot(
      readyPayload({ grantExpiresAtUtc, grantRemainingMs: 300_000 }),
    );

    expect(snapshot?.grantDeadlineMs).toBeGreaterThan(Date.now());
    expect(queueSnapshotAllowsGameLogin(snapshot)).toBe(true);
  });

  it("rejects a grant the server says has run out", () => {
    const grantExpiresAtUtc = new Date(Date.now() + 10 * 60_000).toISOString();
    const snapshot = normalizeQueueSnapshot(
      readyPayload({ GrantExpiresAtUtc: grantExpiresAtUtc, GrantRemainingMs: 0 }),
    );

    expect(queueSnapshotAllowsGameLogin(snapshot)).toBe(false);
  });

  it("trusts the server's grant when it sends no remaining time", () => {
    const grantExpiresAtUtc = new Date(Date.now() - 10 * 60_000).toISOString();
    const snapshot = normalizeQueueSnapshot(readyPayload({ grantExpiresAtUtc }));

    expect(snapshot?.grantDeadlineMs).toBeNull();
    expect(queueSnapshotAllowsGameLogin(snapshot)).toBe(true);
  });

  it("still needs a grant for an ordinary queued admission", () => {
    const snapshot = normalizeQueueSnapshot(readyPayload({ grantRemainingMs: 300_000 }));

    expect(queueSnapshotAllowsGameLogin(snapshot)).toBe(false);
  });
});
