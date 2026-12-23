import { apiFetch, apiStream } from "./client";
import { readServerSentEvents } from "./server-sent-events";

/** Mirrors the server's QuestionOutcome. */
export type QuestionOutcome = "Asking" | "Answered" | "Uncited" | "NotFound" | "Stopped" | "Failed";

export interface AnswerSource {
  number: number;
  documentId: string;
  documentName: string;
  breadcrumb?: string | null;
  pageNumber?: number | null;
  text: string;
}

export type AnswerEvent =
  | { type: "sources"; sources: AnswerSource[] }
  | { type: "text"; text: string }
  | { type: "citation"; number: number }
  | {
      type: "finished";
      questionId: string;
      outcome: QuestionOutcome;
      questionsLeftToday: number;
    }
  | { type: "interrupted"; reason: string };

export interface PastQuestion {
  id: string;
  text: string;
  answer?: string | null;
  outcome: QuestionOutcome;
  sources: AnswerSource[];
  askedAt: string;
}

export interface Demo {
  documents: string[];
  suggestedQuestions: string[];
}

export type Ask = (text: string, signal: AbortSignal) => AsyncGenerator<AnswerEvent>;

const EVENT_TYPES = new Set(["sources", "text", "citation", "finished", "interrupted"]);

export function askQuestion(tenantId: string, text: string, signal: AbortSignal) {
  return ask(`/api/v1/tenants/${tenantId}/questions`, text, signal, false);
}

export function askDemoQuestion(text: string, signal: AbortSignal) {
  return ask("/api/v1/demo/questions", text, signal, true);
}

export function listQuestions(tenantId: string): Promise<PastQuestion[]> {
  return apiFetch<PastQuestion[]>(`/api/v1/tenants/${tenantId}/questions`, { cache: "no-store" });
}

export function getDemo(): Promise<Demo> {
  return apiFetch<Demo>("/api/v1/demo", { anonymous: true, cache: "no-store" });
}

async function* ask(
  path: string,
  text: string,
  signal: AbortSignal,
  anonymous: boolean,
): AsyncGenerator<AnswerEvent> {
  const body = await apiStream(path, { method: "POST", body: { text }, signal, anonymous });

  for await (const { event, data } of readServerSentEvents(body)) {
    // A newer server may send events this build has not heard of. Skipping them is what lets the
    // two be released separately.
    if (EVENT_TYPES.has(event)) {
      yield { ...(JSON.parse(data) as object), type: event } as AnswerEvent;
    }
  }
}
