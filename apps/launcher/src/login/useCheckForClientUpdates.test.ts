import { describe, expect, it } from "vitest";
import {
  ClientUpdateProgressTracker,
  formatClientUpdateError,
} from "./useCheckForClientUpdates";

const stage = (value: string) => ({
  event: "stage" as const,
  data: { stage: value },
});

const verification = (checkedFiles: number, totalFiles: number) => ({
  event: "verification" as const,
  data: {
    phase: "verifying" as const,
    checkedFiles,
    totalFiles,
    currentFile: "",
  },
});

describe("formatClientUpdateError", () => {
  it.each([
    [
      "Error invoking remote method 'blackthorn:invoke': net::ERR_CONTENT_LENGTH_MISMATCH",
      "download was incomplete",
    ],
    [
      "EPERM: operation not permitted, mkdir 'D:'",
      "could not write to the game folder",
    ],
    [
      "ENOENT: no such file, rename 'skin186.mpk.live-part-123'",
      "file or folder",
    ],
    ["ENOSPC: no space left on device", "not enough free disk space"],
  ])("explains patch failure %s", (error, expected) => {
    const message = formatClientUpdateError(new Error(error));
    expect(message).toContain(expected);
    expect(message).not.toContain("blackthorn:invoke");
  });
  it("turns transport failures into actionable connection guidance", () => {
    const message = formatClientUpdateError(new TypeError("fetch failed"));

    expect(message).toContain(
      "connection to the game file server was interrupted",
    );
    expect(message).toContain("VPN");
    expect(message).toContain("firewall");
  });

  it("explains Electron DNS failures without exposing the IPC wrapper", () => {
    const message = formatClientUpdateError(
      new Error(
        "Error invoking remote method 'blackthorn:invoke': Error: net::ERR_NAME_NOT_RESOLVED",
      ),
    );

    expect(message).toContain("Could not resolve the game file server address");
    expect(message).toContain("DNS");
    expect(message).not.toContain("blackthorn:invoke");
  });

  it("keeps HTTP failures visible and adds retry guidance", () => {
    const message = formatClientUpdateError(
      new Error("Failed to fetch client.json: HTTP 503."),
    );

    expect(message).toContain("returned HTTP 503");
    expect(message).toContain("VPN");
    expect(message).toContain("try again");
  });

  it("preserves the live-repair gate message", () => {
    expect(
      formatClientUpdateError(
        new Error("Live game files require repair before entering the realm."),
      ),
    ).toBe("Live game files require repair before entering the realm.");
  });

  it("turns invalid Windows game paths into settings guidance", () => {
    const message = formatClientUpdateError(
      new Error(
        'Native command "check_live_client" failed: The configured game path is not an absolute Windows folder path.',
      ),
    );

    expect(message).toContain("re-select the folder");
    expect(message).not.toContain("EPERM");
  });
});

describe("ClientUpdateProgressTracker", () => {
  it("does not show the elevated retry's duplicate verification", () => {
    const tracker = new ClientUpdateProgressTracker("repairing", true);

    expect(tracker.handle(stage("Installing"))?.percent).toBe(0);
    expect(tracker.handle(verification(10, 10))?.percent).toBe(100);

    // The elevated worker starts with the same stage and verifies again. It
    // must not make the already completed operation appear to restart.
    expect(tracker.handle(stage("Installing"))).toBeUndefined();
    expect(tracker.handle(verification(0, 10))).toBeUndefined();

    expect(
      tracker.handle({
        event: "download-plan",
        data: { files: 1, totalBytes: 100 },
      }),
    ).toMatchObject({ stage: "Repairing", percent: 0 });
  });

  it("keeps verification and scan stages aligned with launcher labels", () => {
    const tracker = new ClientUpdateProgressTracker("patching", false);

    expect(tracker.handle(verification(1, 2))).toMatchObject({
      stage: "Verifying",
    });
    expect(
      tracker.handle({
        event: "scanning",
        data: { file: "client.dat", fileNumber: 1, total: 2 },
      }),
    ).toMatchObject({ stage: "Scanning" });
  });

  it("canonicalizes detailed stages from older progress emitters", () => {
    const tracker = new ClientUpdateProgressTracker("patching", false);

    expect(tracker.handle(stage("Verifying Files..."))).toMatchObject({
      stage: "Verifying",
    });
    expect(tracker.handle(stage("Scanning Files"))).toMatchObject({
      stage: "Scanning",
    });
  });

  it("shows live install downloads and aggregates concurrent files", () => {
    const tracker = new ClientUpdateProgressTracker("patching", false);
    tracker.handle(stage("Installing"));

    expect(
      tracker.handle({
        event: "download-plan",
        data: { files: 2, totalBytes: 100 },
      }),
    ).toMatchObject({ status: "patching", stage: "Installing", percent: 0 });

    tracker.handle({
      event: "started",
      data: {
        file: "a.bin",
        fileNumber: 1,
        total: 2,
        contentLength: 50,
      },
    });
    tracker.handle({
      event: "started",
      data: {
        file: "b.bin",
        fileNumber: 2,
        total: 2,
        contentLength: 50,
      },
    });

    expect(
      tracker.handle({
        event: "progress",
        data: { file: "a.bin", downloaded: 25, contentLength: 50 },
      }),
    ).toMatchObject({ percent: 12 });
    expect(
      tracker.handle({
        event: "progress",
        data: { file: "b.bin", downloaded: 25, contentLength: 50 },
      }),
    ).toMatchObject({ percent: 25 });
  });

  it.each([
    ["repair", "repairing" as const, "Repairing", 0, 50],
    ["install", "patching" as const, "Installing", 0, 25],
    ["patch", "patching" as const, "Patching", 75, 87],
  ])(
    "shows %s progress when the polled helper status misses the download plan",
    (
      _name,
      operation,
      expectedStage,
      expectedStartedPercent,
      expectedProgressPercent,
    ) => {
      const tracker = new ClientUpdateProgressTracker(operation, false);
      tracker.handle(stage(expectedStage));

      // The helper status file is polled rather than being an event queue. If
      // the plan write is replaced before the next poll, started/progress must
      // still be enough to render a useful percentage.
      expect(
        tracker.handle({
          event: "started",
          data: {
            file: "repair.bin",
            fileNumber: 1,
            total: 1,
            contentLength: 100,
            stage: expectedStage,
          },
        }),
      ).toMatchObject({
        stage: expectedStage,
        percent: expectedStartedPercent,
      });
      expect(
        tracker.handle({
          event: "progress",
          data: { file: "repair.bin", downloaded: 50, contentLength: 100 },
        }),
      ).toMatchObject({
        stage: expectedStage,
        percent: expectedProgressPercent,
      });
    },
  );

  it("uses completion metadata when the helper skips start and byte events", () => {
    const tracker = new ClientUpdateProgressTracker("repairing", false);
    tracker.handle(stage("Installing"));
    tracker.handle({
      event: "download-plan",
      data: { files: 1, totalBytes: 100 },
    });

    expect(
      tracker.handle({
        event: "finished",
        data: {
          file: "repair.bin",
          fileNumber: 1,
          total: 1,
          contentLength: 100,
          success: true,
        },
      }),
    ).toMatchObject({ stage: "Repairing", percent: 100 });
  });
});
