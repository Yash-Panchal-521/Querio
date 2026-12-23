import assert from "node:assert/strict";
import { test } from "node:test";
import { readServerSentEvents, type ServerSentEvent } from "./server-sent-events.ts";

const stream = (text: string, size: number) => {
  const bytes = new TextEncoder().encode(text);
  let at = 0;

  return new ReadableStream<Uint8Array>({
    pull(controller) {
      if (at >= bytes.length) {
        controller.close();
        return;
      }

      controller.enqueue(bytes.slice(at, at + size));
      at += size;
    },
  });
};

async function read(text: string, size = 1_000): Promise<ServerSentEvent[]> {
  const events: ServerSentEvent[] = [];

  for await (const event of readServerSentEvents(stream(text, size))) {
    events.push(event);
  }

  return events;
}

test("wherever the network breaks a stream, the same events come out", async () => {
  const text =
    'event: text\r\ndata: {"text":"26 weeks – café 🙂"}\r\n\r\nevent: finished\ndata: {}\n\n';
  const expected = [
    { event: "text", data: '{"text":"26 weeks – café 🙂"}' },
    { event: "finished", data: "{}" },
  ];

  for (let size = 1; size < text.length; size += 1) {
    assert.deepEqual(await read(text, size), expected, `${size} bytes at a time`);
  }
});

test("comments and keep-alives are not events", async () => {
  assert.deepEqual(await read(": still here\n\ndata: a\ndata: b\n\n"), [
    { event: "message", data: "a\nb" },
  ]);
});

test("an event cut off by a dropped connection is not delivered half-finished", async () => {
  assert.deepEqual(await read('data: 1\n\ndata: {"tex'), [{ event: "message", data: "1" }]);
});

test("stopping early closes the connection", async () => {
  let cancelled = false;

  const endless = new ReadableStream<Uint8Array>({
    pull: (controller) => controller.enqueue(new TextEncoder().encode("data: x\n\n")),
    cancel: () => {
      cancelled = true;
    },
  });

  for await (const event of readServerSentEvents(endless)) {
    assert.equal(event.data, "x");
    break;
  }

  assert.equal(cancelled, true);
});
