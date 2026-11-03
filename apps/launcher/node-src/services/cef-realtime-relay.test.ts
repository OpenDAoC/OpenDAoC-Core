import assert from "node:assert/strict";
import test from "node:test";
import { CefRealtimeRelay } from "./cef-realtime-relay.ts";

test("CEF realtime relay authenticates, streams messages and forwards commands", async () => {
  const commands: unknown[] = [];
  const relay = new CefRealtimeRelay(
    (command) => {
      commands.push(command);
    },
    undefined,
    {
      version: 1,
      windows: [
        {
          key: "patchnotes",
          path: "/btui/patchnotes",
          width: 600,
          height: 700,
          x: 20,
          y: 20,
          aliases: [{ windowName: "PatchNotes" }],
        },
      ],
    },
  );
  const endpoint = await relay.start();

  try {
    assert.notEqual(endpoint.commandUrl, endpoint.url);
    const unauthorized = await fetch(`${endpoint.commandUrl}/commands`, {
      method: "POST",
      body: "{}",
    });
    assert.equal(unauthorized.status, 401);

    relay.publish({
      Type: 4,
      Data: { WindowName: "PatchNotes" },
      ExtraData: { PatchNotes: ["Latest notes"] },
    });

    const streamResponse = await fetch(
      `${endpoint.url}/events?token=${endpoint.token}&surface=map`,
    );
    assert.equal(streamResponse.status, 200);
    const reader = streamResponse.body!.getReader();
    const decoder = new TextDecoder();
    assert.match(decoder.decode((await reader.read()).value), /connected/);

    const patchNotesStreamResponse = await fetch(
      `${endpoint.url}/events?token=${endpoint.token}&surface=patchnotes`,
    );
    assert.equal(patchNotesStreamResponse.status, 200);
    const patchNotesReader = patchNotesStreamResponse.body!.getReader();
    const replayedPatchNotes = decoder.decode(
      (await patchNotesReader.read()).value,
    );
    assert.match(replayedPatchNotes, /connected/);
    assert.match(replayedPatchNotes, /Latest notes/);

    const craftStreamResponse = await fetch(
      `${endpoint.url}/events?token=${endpoint.token}&surface=craft`,
    );
    assert.equal(craftStreamResponse.status, 200);
    const craftReader = craftStreamResponse.body!.getReader();
    assert.match(decoder.decode((await craftReader.read()).value), /connected/);

    relay.publish({ Type: 12, Data: [{ id: "marker" }] });
    const messageFrame = decoder.decode((await reader.read()).value);
    assert.match(messageFrame, /"Type":12/);
    assert.match(messageFrame, /"id":"marker"/);

    relay.publish({ Type: 4, Data: { WindowName: "Craft" } });
    const craftMessageFrame = decoder.decode((await craftReader.read()).value);
    assert.match(craftMessageFrame, /"Type":4/);
    assert.doesNotMatch(craftMessageFrame, /"Type":12/);

    // A later visibility-only request must not erase the cached payload for a
    // lazily-created surface that reconnects after the request was published.
    relay.publish({ Type: 4, Data: { WindowName: "PatchNotes" } });
    const reconnectedPatchNotesStream = await fetch(
      `${endpoint.url}/events?token=${endpoint.token}&surface=patchnotes`,
    );
    const reconnectedPatchNotesReader =
      reconnectedPatchNotesStream.body!.getReader();
    const reconnectedPatchNotes = decoder.decode(
      (await reconnectedPatchNotesReader.read()).value,
    );
    assert.match(reconnectedPatchNotes, /Latest notes/);

    const commandResponse = await fetch(
      `${endpoint.commandUrl}/commands?token=${endpoint.token}`,
      {
        method: "POST",
        headers: { "content-type": "text/plain" },
        body: JSON.stringify({
          command: "SendMapPing",
          payload: { zoneId: 1, x: 2, y: 3 },
        }),
      },
    );
    assert.equal(commandResponse.status, 204);
    assert.deepEqual(commands, [
      {
        command: "SendMapPing",
        payload: { zoneId: 1, x: 2, y: 3 },
      },
    ]);
    await reader.cancel();
    await craftReader.cancel();
    await patchNotesReader.cancel();
    await reconnectedPatchNotesReader.cancel();
  } finally {
    await relay.stop();
  }
});

test("CEF realtime relay streams map objects to every surface that asked for them", async () => {
  const relay = new CefRealtimeRelay(() => {}, undefined, {
    version: 1,
    windows: [
      {
        key: "map",
        path: "/btui/map",
        width: 976,
        height: 641,
        x: 20,
        y: 20,
        aliases: [{ windowName: "Map" }],
        mapObjects: true,
      },
      {
        key: "ezcompass",
        path: "/btui/ezcompass",
        width: 520,
        height: 59,
        x: 380,
        y: 20,
        aliases: [{ windowName: "EzCompass" }],
        mapObjects: true,
      },
      {
        key: "craft",
        path: "/btui/craft",
        width: 840,
        height: 572,
        x: 500,
        y: 250,
        aliases: [{ windowName: "Craft" }],
      },
    ],
  });
  const endpoint = await relay.start();
  const decoder = new TextDecoder();

  const openSurface = async (surface: string) => {
    const response = await fetch(
      `${endpoint.url}/events?token=${endpoint.token}&surface=${surface}`,
    );
    assert.equal(response.status, 200);
    const reader = response.body!.getReader();
    assert.match(decoder.decode((await reader.read()).value), /connected/);
    return reader;
  };

  try {
    const compassReader = await openSurface("ezcompass");
    const mapReader = await openSurface("map");
    const craftReader = await openSurface("craft");

    // The player's own position, which is what the compass points from.
    relay.publish({ Type: 12, Data: [{ id: "me", type: "MainPlayer" }] });

    for (const [name, reader] of [
      ["compass", compassReader],
      ["map", mapReader],
    ] as const) {
      const frame = decoder.decode((await reader.read()).value);
      assert.match(frame, /"Type":12/, `${name} surface missed map objects`);
      assert.match(frame, /"MainPlayer"/);
    }

    // A surface that never plots markers is still spared the traffic.
    relay.publish({ Type: 4, Data: { WindowName: "Craft" } });
    const craftFrame = decoder.decode((await craftReader.read()).value);
    assert.match(craftFrame, /"Type":4/);
    assert.doesNotMatch(craftFrame, /"Type":12/);

    await compassReader.cancel();
    await mapReader.cancel();
    await craftReader.cancel();
  } finally {
    await relay.stop();
  }
});

/**
 * Chromium allows six simultaneous HTTP connections per host across the whole
 * request context the surfaces share, so held-open SSE streams starved every
 * surface past the sixth — the effect and tooltip windows, which open last.
 * More than six sockets have to be able to hold the stream at once.
 */
test("CEF realtime relay streams to more surfaces than the HTTP connection limit", async () => {
  const relay = new CefRealtimeRelay(() => {});
  const endpoint = await relay.start();
  const surfaces = [
    "map",
    "craft",
    "inventory",
    "minimenu",
    "btmenu",
    "patchnotes",
    "positiveeffects",
    "negativeeffects",
  ];

  const open = (surface: string) =>
    new Promise<{ socket: WebSocket; frames: string[] }>((resolve, reject) => {
      const url = new URL(endpoint.url.replace(/^http/, "ws"));
      url.pathname = "/events";
      url.searchParams.set("token", endpoint.token);
      url.searchParams.set("surface", surface);
      const socket = new WebSocket(url);
      const frames: string[] = [];
      socket.addEventListener("message", (event) =>
        frames.push(String(event.data)),
      );
      socket.addEventListener("error", reject);
      socket.addEventListener("open", () => resolve({ socket, frames }));
    });

  try {
    const clients = await Promise.all(surfaces.map(open));

    relay.publish({ Type: "StatusEffectsChanged", Data: { Seq: 7 } });
    await new Promise((resolve) => setTimeout(resolve, 100));

    for (const [index, client] of clients.entries()) {
      assert.deepEqual(
        client.frames,
        ['{"Type":"StatusEffectsChanged","Data":{"Seq":7}}'],
        `${surfaces[index]} surface missed the push`,
      );
      client.socket.close();
    }
  } finally {
    await relay.stop();
  }
});

test("CEF realtime relay sends floating UI events only to its persistent surface", async () => {
  const relay = new CefRealtimeRelay(() => {});
  const endpoint = await relay.start();

  const open = (surface: string) =>
    new Promise<{ socket: WebSocket; frames: string[] }>((resolve, reject) => {
      const url = new URL(endpoint.url.replace(/^http/, "ws"));
      url.pathname = "/events";
      url.searchParams.set("token", endpoint.token);
      url.searchParams.set("surface", surface);
      const socket = new WebSocket(url);
      const frames: string[] = [];
      socket.addEventListener("message", (event) =>
        frames.push(String(event.data)),
      );
      socket.addEventListener("error", reject);
      socket.addEventListener("open", () => resolve({ socket, frames }));
    });

  try {
    const floating = await open("floatingui");
    const map = await open("map");

    relay.publish({ Type: 26, Data: { type: 1, amount: 123 } });
    await new Promise((resolve) => setTimeout(resolve, 100));

    assert.deepEqual(floating.frames, [
      '{"Type":26,"Data":{"type":1,"amount":123}}',
    ]);
    assert.deepEqual(map.frames, []);
    floating.socket.close();
    map.socket.close();
  } finally {
    await relay.stop();
  }
});

/**
 * One character, one payload: a surface that opens after the launcher has
 * already described the player takes what is known rather than asking the
 * server for a copy of its own.
 */
test("CEF realtime relay replays the last player info to a surface that connects later", async () => {
  const relay = new CefRealtimeRelay(() => {});
  const endpoint = await relay.start();
  const decoder = new TextDecoder();

  try {
    relay.publish({ Type: 13, Data: { name: "Telchar", isValid: true } });

    const stream = await fetch(
      `${endpoint.url}/events?token=${endpoint.token}&surface=craft`,
    );
    const reader = stream.body!.getReader();
    const firstFrames = decoder.decode((await reader.read()).value);
    assert.match(firstFrames, /"Type":13/);
    assert.match(firstFrames, /Telchar/);

    // The replay is the latest snapshot, not the first one seen.
    relay.publish({ Type: 13, Data: { name: "Loriel", isValid: true } });
    const socketUrl = new URL(endpoint.url.replace(/^http/, "ws"));
    socketUrl.pathname = "/events";
    socketUrl.searchParams.set("token", endpoint.token);
    socketUrl.searchParams.set("surface", "inventory");
    const frames: string[] = [];
    const socket = new WebSocket(socketUrl);
    socket.addEventListener("message", (event) =>
      frames.push(String(event.data)),
    );
    await new Promise((resolve, reject) => {
      socket.addEventListener("open", resolve);
      socket.addEventListener("error", reject);
    });
    await new Promise((resolve) => setTimeout(resolve, 100));

    assert.deepEqual(frames, [
      '{"Type":13,"Data":{"name":"Loriel","isValid":true}}',
    ]);
    socket.close();
    await reader.cancel();
  } finally {
    await relay.stop();
  }
});

test("CEF realtime relay rejects an unauthenticated stream socket", async () => {
  const relay = new CefRealtimeRelay(() => {});
  const endpoint = await relay.start();

  try {
    const url = new URL(endpoint.url.replace(/^http/, "ws"));
    url.pathname = "/events";
    url.searchParams.set("token", "wrong");
    const socket = new WebSocket(url);
    await new Promise<void>((resolve, reject) => {
      socket.addEventListener("open", () =>
        reject(new Error("an unauthenticated socket was accepted")),
      );
      socket.addEventListener("error", () => resolve());
    });
  } finally {
    await relay.stop();
  }
});

test("CEF realtime relay returns command results to the calling surface", async () => {
  const relay = new CefRealtimeRelay((command) => ({
    command: command.command,
    saved: true,
    address: 0x00400000n,
  }));
  const endpoint = await relay.start();

  try {
    const response = await fetch(
      `${endpoint.commandUrl}/commands?token=${endpoint.token}`,
      {
        method: "POST",
        headers: { "content-type": "text/plain" },
        body: JSON.stringify({ command: "InvokeNative" }),
      },
    );
    assert.equal(response.status, 200);
    assert.deepEqual(await response.json(), {
      command: "InvokeNative",
      saved: true,
      address: "4194304",
    });
  } finally {
    await relay.stop();
  }
});

test("CEF realtime relay drops a surface that stops answering pings", async () => {
  const { connect } = await import("node:net");
  const relay = new CefRealtimeRelay(() => undefined);
  const endpoint = await relay.start();
  const port = Number(new URL(endpoint.url).port);
  // A raw upgrade that never answers pings, as a hung renderer would.
  const raw = connect(port, "127.0.0.1");
  try {
    await new Promise<void>((resolve, reject) => {
      raw.once("error", reject);
      raw.write(
        `GET /events?token=${endpoint.token}&surface=map HTTP/1.1\r\n` +
          "Host: 127.0.0.1\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
          "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n\r\n",
      );
      raw.once("data", (chunk) => {
        assert.match(chunk.toString(), /^HTTP\/1\.1 101/);
        resolve();
      });
    });
    raw.pause();
    const internals = relay as unknown as {
      checkHeartbeats(): void;
      socketClients: Map<unknown, unknown>;
    };
    assert.equal(internals.socketClients.size, 1);
    internals.checkHeartbeats();
    assert.equal(internals.socketClients.size, 1);
    internals.checkHeartbeats();
    await new Promise((resolve) => setTimeout(resolve, 50));
    assert.equal(internals.socketClients.size, 0);
  } finally {
    raw.destroy();
    await relay.stop();
  }
});
