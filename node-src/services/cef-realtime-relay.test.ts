import assert from "node:assert/strict";
import test from "node:test";
import { CefRealtimeRelay } from "./cef-realtime-relay.ts";

test("CEF realtime relay authenticates, streams messages and forwards commands", async () => {
  const commands: unknown[] = [];
  const relay = new CefRealtimeRelay((command) => {
    commands.push(command);
  });
  const endpoint = await relay.start();

  try {
    const unauthorized = await fetch(`${endpoint.url}/commands`, {
      method: "POST",
      body: "{}",
    });
    assert.equal(unauthorized.status, 401);

    const streamResponse = await fetch(
      `${endpoint.url}/events?token=${endpoint.token}&surface=map`,
    );
    assert.equal(streamResponse.status, 200);
    const reader = streamResponse.body!.getReader();
    const decoder = new TextDecoder();
    assert.match(decoder.decode((await reader.read()).value), /connected/);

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

    const commandResponse = await fetch(
      `${endpoint.url}/commands?token=${endpoint.token}`,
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
  } finally {
    await relay.stop();
  }
});
