import assert from "node:assert/strict";
import test from "node:test";
import type { SetActivity } from "@xhayper/discord-rpc";
import {
  DiscordPresenceService,
  type DiscordPresenceClient,
  type DiscordPresenceLogger,
} from "./discord-presence.ts";

class FakeClient implements DiscordPresenceClient {
  loginCalls = 0;
  destroyCalls = 0;
  clearCalls = 0;
  activities: SetActivity[] = [];
  loginError: Error | undefined;
  readonly user = {
    setActivity: async (activity: SetActivity) => {
      this.activities.push(activity);
    },
    clearActivity: async () => {
      this.clearCalls++;
    },
  };

  async login(): Promise<void> {
    this.loginCalls++;
    if (this.loginError) throw this.loginError;
  }

  async destroy(): Promise<void> {
    this.destroyCalls++;
  }
}

function logger(): DiscordPresenceLogger & { warnings: unknown[][] } {
  const warnings: unknown[][] = [];
  return {
    info() {},
    warn: (...args: unknown[]) => {
      warnings.push(args);
    },
    warnings,
  };
}

test("sets the legacy Blackthorn activity after connecting", async () => {
  const client = new FakeClient();
  const service = new DiscordPresenceService(
    () => client,
    logger(),
    () => new Date(1_700_000_000_000),
  );

  await service.setPlaying();

  assert.equal(client.loginCalls, 1);
  assert.deepEqual(client.activities, [
    {
      details: "https://blackthorn-daoc.com/",
      detailsUrl: "https://blackthorn-daoc.com/",
      startTimestamp: new Date(1_700_000_000_000),
      state: "Dark Age of Camelot Freeshard",
      largeImageKey: "server-logo",
      largeImageText: "Blackthorn DAoC",
      partyId: "blackthorn-daoc",
      partySize: 0,
      partyMax: 0,
    },
  ]);

  await service.setPlaying();
  assert.equal(client.loginCalls, 1);
  assert.equal(client.activities.length, 1);
});

test("clears activity and closes IPC on game exit", async () => {
  const client = new FakeClient();
  const service = new DiscordPresenceService(() => client, logger());

  await service.setPlaying();
  await service.clear();

  assert.equal(client.clearCalls, 1);
  assert.equal(client.destroyCalls, 1);
});

test("Discord absence is logged and never rejects game launch", async () => {
  const client = new FakeClient();
  client.loginError = new Error("Discord IPC unavailable");
  const log = logger();
  const service = new DiscordPresenceService(() => client, log);

  await assert.doesNotReject(service.setPlaying());
  assert.equal(client.destroyCalls, 1);
  assert.equal(log.warnings.length, 1);
});
