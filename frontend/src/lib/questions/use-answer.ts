"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import { ApiError } from "@/lib/api/api-error";
import { toApiMessage } from "@/lib/api/api-messages";
import type { Ask } from "@/lib/api/questions";
import { advance, SEARCHING, type AnswerState } from "./answer";

const DROPPED = "The connection dropped before the answer was finished. Try again.";

export interface AskedQuestion {
  /** Distinguishes asking the same thing twice. */
  key: number;
  text: string;
  answer: AnswerState;
}

/**
 * One question at a time, from the first keystroke of the answer to the last.
 *
 * Leaving the page aborts the request, which the server notices: it stops the model rather than
 * paying for an answer nobody is reading.
 */
export function useAnswer(ask: Ask, onSettled?: () => void) {
  const [asked, setAsked] = useState<AskedQuestion | null>(null);
  const [refusal, setRefusal] = useState<string | null>(null);
  const [left, setLeft] = useState<number | null>(null);
  const running = useRef<AbortController | null>(null);
  const count = useRef(0);

  useEffect(() => () => running.current?.abort(), []);

  const submit = useCallback(
    async (text: string) => {
      running.current?.abort();

      const controller = new AbortController();
      running.current = controller;

      const key = (count.current += 1);
      let answer: AnswerState = SEARCHING;

      const show = (next: AnswerState) => {
        answer = next;

        // An older question that is still winding down must not write over a newer one.
        if (running.current === controller) {
          setAsked({ key, text, answer });
        }
      };

      setRefusal(null);
      show(SEARCHING);

      try {
        for await (const event of ask(text, controller.signal)) {
          show(advance(answer, event));

          if (event.type === "finished") {
            setLeft(event.questionsLeftToday);
          }
        }

        if (answer.phase === "searching" || answer.phase === "writing") {
          show({
            ...answer,
            phase: "interrupted",
            problem: DROPPED,
          });
        }
      } catch (caught) {
        if (controller.signal.aborted) {
          show({ ...answer, phase: "stopped" });
        } else if (answer.phase === "searching") {
          // Refused before it began, so there is no answer to show — only the reason.
          setAsked(null);
          setRefusal(toApiMessage(caught));
        } else {
          // A connection that breaks part-way is reported in the browser's own words, such as
          // "network error", which say nothing useful to the person reading.
          const problem = caught instanceof ApiError ? toApiMessage(caught) : DROPPED;

          show({ ...answer, phase: "interrupted", problem });
        }
      } finally {
        if (running.current === controller) {
          running.current = null;
          onSettled?.();
        }
      }
    },
    [ask, onSettled],
  );

  const stop = useCallback(() => running.current?.abort(), []);

  const busy = asked?.answer.phase === "searching" || asked?.answer.phase === "writing";

  return { asked, refusal, left, busy, submit, stop };
}
