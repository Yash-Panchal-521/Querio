import type { AnswerEvent, AnswerSource, QuestionOutcome } from "@/lib/api/questions";

/** An answer is prose with citations in it, never a string with brackets to go looking for. */
export type AnswerPiece = { kind: "text"; text: string } | { kind: "citation"; number: number };

export interface AnswerBlock {
  kind: "paragraph" | "item";
  pieces: AnswerPiece[];
}

export interface AnswerState {
  phase: "searching" | "writing" | "finished" | "stopped" | "interrupted";
  sources: AnswerSource[];
  pieces: AnswerPiece[];
  outcome: QuestionOutcome | null;
  /** Why it ended early, in words for the person who asked. */
  problem: string | null;
}

export const SEARCHING: AnswerState = {
  phase: "searching",
  sources: [],
  pieces: [],
  outcome: null,
  problem: null,
};

export function advance(state: AnswerState, event: AnswerEvent): AnswerState {
  switch (event.type) {
    case "sources":
      return { ...state, phase: "writing", sources: event.sources };

    case "text": {
      const last = state.pieces.at(-1);

      // Joined as it arrives, so a long answer is a handful of nodes and not one per word.
      return last?.kind === "text"
        ? {
            ...state,
            pieces: [...state.pieces.slice(0, -1), { kind: "text", text: last.text + event.text }],
          }
        : { ...state, pieces: [...state.pieces, { kind: "text", text: event.text }] };
    }

    case "citation":
      return { ...state, pieces: [...state.pieces, { kind: "citation", number: event.number }] };

    case "finished":
      return { ...state, phase: "finished", outcome: event.outcome };

    case "interrupted":
      return { ...state, phase: "interrupted", problem: event.reason };
  }
}

/** A stored answer, where the server has already removed every number that led nowhere. */
export function piecesOf(answer: string): AnswerPiece[] {
  return answer
    .split(/(\[\d+\])/)
    .filter((part) => part.length > 0)
    .map((part) =>
      /^\[\d+\]$/.test(part)
        ? { kind: "citation", number: Number(part.slice(1, -1)) }
        : { kind: "text", text: part },
    );
}

/** Paragraphs and list items. The only structure the model is asked for. */
export function blocksOf(pieces: AnswerPiece[]): AnswerBlock[] {
  const lines: AnswerPiece[][] = [[]];

  for (const piece of pieces) {
    if (piece.kind === "citation") {
      lines.at(-1)!.push(piece);
      continue;
    }

    piece.text.split("\n").forEach((text, index) => {
      if (index > 0) {
        lines.push([]);
      }

      if (text.length > 0) {
        lines.at(-1)!.push({ kind: "text", text });
      }
    });
  }

  return lines
    .filter((line) => line.some((piece) => piece.kind === "citation" || piece.text.trim() !== ""))
    .map((line) => {
      const first = line[0];
      const marker = first?.kind === "text" ? /^\s*(?:[-*•]|\d+[.)])\s+/.exec(first.text) : null;

      return marker && first?.kind === "text"
        ? {
            kind: "item",
            pieces: [{ kind: "text", text: first.text.slice(marker[0].length) }, ...line.slice(1)],
          }
        : { kind: "paragraph", pieces: line };
    });
}

export function citedNumbers(pieces: AnswerPiece[]): Set<number> {
  return new Set(pieces.flatMap((piece) => (piece.kind === "citation" ? [piece.number] : [])));
}

/**
 * A passage without the headings it starts with, when they are already shown as its location.
 * Only whole lines at the start are dropped, so nothing inside the passage is ever altered.
 */
export function quoteOf(source: Pick<AnswerSource, "text" | "breadcrumb">): string {
  const headings = new Set(source.breadcrumb?.split(" › ") ?? []);
  const lines = source.text.split("\n");
  const start = lines.findIndex((line) => line.trim() && !headings.has(line.trim()));

  return start < 0 ? source.text : lines.slice(start).join("\n");
}
