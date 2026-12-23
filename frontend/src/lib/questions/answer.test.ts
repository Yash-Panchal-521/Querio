import assert from "node:assert/strict";
import { test } from "node:test";
import { advance, blocksOf, citedNumbers, piecesOf, quoteOf, SEARCHING } from "./answer.ts";
import type { AnswerEvent } from "@/lib/api/questions";

const play = (...events: AnswerEvent[]) => events.reduce(advance, SEARCHING);

test("an answer grows in place and ends with its outcome", () => {
  const state = play(
    { type: "sources", sources: [] },
    { type: "text", text: "It is " },
    { type: "text", text: "26 weeks " },
    { type: "citation", number: 2 },
    { type: "text", text: "." },
    { type: "finished", questionId: "q", outcome: "Answered", questionsLeftToday: 9 },
  );

  assert.equal(state.phase, "finished");
  assert.equal(state.outcome, "Answered");
  assert.deepEqual(state.pieces, [
    { kind: "text", text: "It is 26 weeks " },
    { kind: "citation", number: 2 },
    { kind: "text", text: "." },
  ]);
});

test("an interrupted answer keeps what had already arrived", () => {
  const state = play({ type: "text", text: "It is " }, { type: "interrupted", reason: "Busy." });

  assert.equal(state.phase, "interrupted");
  assert.equal(state.problem, "Busy.");
  assert.equal(state.pieces.length, 1);
});

test("a stored answer reads the same as a streamed one", () => {
  assert.deepEqual(piecesOf("Both [1][2]. See [note]."), [
    { kind: "text", text: "Both " },
    { kind: "citation", number: 1 },
    { kind: "citation", number: 2 },
    { kind: "text", text: ". See [note]." },
  ]);
});

test("lists keep their citations and paragraphs stay apart", () => {
  const blocks = blocksOf(
    piecesOf("Two things:\n\n- Leave [1]\n- Pay - in full [2]\n1. Numbered\nThe end."),
  );

  assert.deepEqual(
    blocks.map((block) => block.kind),
    ["paragraph", "item", "item", "item", "paragraph"],
  );
  assert.deepEqual(blocks[2]?.pieces, [
    { kind: "text", text: "Pay - in full " },
    { kind: "citation", number: 2 },
  ]);
});

test("each cited passage counts once however often it is cited", () => {
  assert.deepEqual([...citedNumbers(piecesOf("A [2]. B [1]. C [2]."))], [2, 1]);
});

test("a quoted passage drops only the headings already shown as its location", () => {
  const breadcrumb = "Guide › Lost devices";

  assert.equal(
    quoteOf({ breadcrumb, text: "Guide\n\nLost devices\n\nCall us.\n\nGuide" }),
    "Call us.\n\nGuide",
  );
  assert.equal(quoteOf({ breadcrumb: null, text: "Guide\n\nCall us." }), "Guide\n\nCall us.");
  assert.equal(quoteOf({ breadcrumb, text: "Lost devices" }), "Lost devices");
});
