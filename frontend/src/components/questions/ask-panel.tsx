"use client";

import { useId, useRef, useState } from "react";
import { ArrowUp, Square } from "lucide-react";
import { AnswerView } from "@/components/questions/answer-view";
import { Alert } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import type { Ask } from "@/lib/api/questions";
import type { AnswerState } from "@/lib/questions/answer";
import { useAnswer } from "@/lib/questions/use-answer";

/** Mirrors QuestionLimits.MaxTextLength on the server. */
const MAX_LENGTH = 500;

/** When what is left is worth mentioning. Before that it is a number nobody asked for. */
const RUNNING_LOW = 10;

export function AskPanel({
  ask,
  suggestions = [],
  note,
  documentHref,
  onSettled,
}: {
  ask: Ask;
  suggestions?: string[];
  /** Something to know before typing, kept under the box the whole time. */
  note?: string;
  documentHref?: (documentId: string) => string;
  onSettled?: () => void;
}) {
  const id = useId();
  const input = useRef<HTMLTextAreaElement>(null);
  const [text, setText] = useState("");
  const { asked, refusal, left, busy, submit, stop } = useAnswer(ask, onSettled);

  function send(question: string) {
    const trimmed = question.trim();

    if (trimmed && !busy) {
      setText("");
      void submit(trimmed);
    } else if (!trimmed) {
      input.current?.focus();
    }
  }

  return (
    <div className="flex flex-col gap-6">
      <form
        onSubmit={(event) => {
          event.preventDefault();
          send(text);
        }}
        className="flex flex-col gap-2"
      >
        <label htmlFor={id} className="sr-only">
          Your question
        </label>
        <div className="border-input bg-background focus-within:border-ring focus-within:ring-ring/25 flex items-end gap-2 rounded-xl border p-2 shadow-xs transition-[border-color,box-shadow] duration-150 focus-within:ring-[3px]">
          <textarea
            id={id}
            aria-describedby={note ? `${id}-note` : undefined}
            ref={input}
            value={text}
            rows={2}
            maxLength={MAX_LENGTH}
            placeholder="Ask in your own words"
            onChange={(event) => setText(event.target.value)}
            onKeyDown={(event) => {
              // Enter sends and Shift+Enter breaks the line. Not while an input method is still
              // composing, where Enter means "accept this word".
              if (event.key === "Enter" && !event.shiftKey && !event.nativeEvent.isComposing) {
                event.preventDefault();
                send(text);
              }
            }}
            className="placeholder:text-muted-foreground field-sizing-content max-h-48 min-h-14 flex-1 resize-none bg-transparent px-2 py-1.5 text-base focus-visible:outline-none sm:text-sm"
          />
          {busy ? (
            <Button variant="secondary" onClick={stop}>
              <Square />
              Stop
            </Button>
          ) : (
            <Button type="submit">
              <ArrowUp />
              Ask
            </Button>
          )}
        </div>
        {note ? (
          <p id={`${id}-note`} className="text-muted-foreground text-xs text-pretty">
            {note}
          </p>
        ) : null}
        {left !== null && left <= RUNNING_LOW ? (
          <p className="text-muted-foreground text-xs">
            {left === 0
              ? "That was today's last question. More at midnight UTC."
              : `${left} question${left === 1 ? "" : "s"} left today.`}
          </p>
        ) : null}
      </form>

      {!asked && suggestions.length > 0 ? (
        <div className="flex flex-col gap-2">
          <p className="text-muted-foreground text-sm">Try one of these:</p>
          <ul className="flex flex-wrap gap-2">
            {suggestions.map((suggestion) => (
              <li key={suggestion}>
                <button
                  type="button"
                  onClick={() => send(suggestion)}
                  className="border-border bg-background hover:bg-accent focus-visible:ring-ring min-h-9 rounded-lg border px-3 py-1.5 text-left text-sm shadow-xs transition-colors focus-visible:ring-2 focus-visible:outline-none"
                >
                  {suggestion}
                </button>
              </li>
            ))}
          </ul>
        </div>
      ) : null}

      {refusal ? <Alert tone="error">{refusal}</Alert> : null}

      {/* Announced as stages. Reading every word aloud as it lands would be unusable. */}
      <p role="status" className="sr-only">
        {asked ? describe(asked.answer) : ""}
      </p>

      {asked ? (
        <article aria-busy={busy} className="flex flex-col gap-4">
          <h2 className="text-lg font-semibold tracking-tight text-pretty">{asked.text}</h2>
          <AnswerView key={asked.key} answer={asked.answer} documentHref={documentHref} />
        </article>
      ) : null}
    </div>
  );
}

function describe(answer: AnswerState): string {
  switch (answer.phase) {
    case "searching":
      return "Searching your documents.";
    case "writing":
      return "Writing the answer.";
    case "stopped":
      return "Stopped.";
    case "interrupted":
      return "The answer is incomplete.";
    case "finished":
      return answer.outcome === "NotFound" ? "No answer was found." : "The answer is ready.";
  }
}
