export interface ServerSentEvent {
  event: string;
  data: string;
}

/**
 * Reads a `text/event-stream` body.
 *
 * Written out because `EventSource` can only GET and cannot carry a bearer token, and asking a
 * question needs both. Network chunks break anywhere — inside a line, inside a character — so
 * nothing is parsed until its blank line has arrived.
 */
export async function* readServerSentEvents(
  body: ReadableStream<Uint8Array>,
): AsyncGenerator<ServerSentEvent> {
  const reader = body.getReader();
  const decoder = new TextDecoder();
  let pending = "";

  try {
    while (true) {
      const { done, value } = await reader.read();

      pending += done ? decoder.decode() : decoder.decode(value, { stream: true });

      // A lone trailing \r may be the first half of \r\n, so it waits for the next chunk.
      const ready = done || !pending.endsWith("\r") ? pending : pending.slice(0, -1);
      const held = pending.slice(ready.length);
      const blocks = ready.replace(/\r\n?/g, "\n").split("\n\n");

      pending = (blocks.pop() ?? "") + held;

      for (const block of blocks) {
        const event = parseBlock(block);

        if (event) {
          yield event;
        }
      }

      // An event cut off before its blank line is incomplete, and the format says to drop it.
      if (done) {
        return;
      }
    }
  } finally {
    // Also runs when the caller stops early, which is what closes the connection and tells the
    // server to stop writing.
    await reader.cancel().catch(() => undefined);
  }
}

function parseBlock(block: string): ServerSentEvent | null {
  let event = "message";
  const data: string[] = [];

  for (const line of block.split("\n")) {
    const colon = line.indexOf(":");
    const field = colon === -1 ? line : line.slice(0, colon);
    const value = colon === -1 ? "" : line.slice(colon + 1).replace(/^ /, "");

    if (field === "event") {
      event = value;
    } else if (field === "data") {
      data.push(value);
    }
  }

  return data.length > 0 ? { event, data: data.join("\n") } : null;
}
