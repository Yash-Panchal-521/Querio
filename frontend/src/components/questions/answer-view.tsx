"use client";

import { Fragment, useId, useState } from "react";
import Link from "next/link";
import { FileText, SearchX, TriangleAlert } from "lucide-react";
import type { AnswerSource } from "@/lib/api/questions";
import {
  blocksOf,
  citedNumbers,
  quoteOf,
  type AnswerBlock,
  type AnswerPiece,
  type AnswerState,
} from "@/lib/questions/answer";
import { cn } from "@/lib/utils";

type DocumentHref = ((documentId: string) => string) | undefined;

/**
 * An answer and the passages behind it.
 *
 * A citation moves to its passage on the same page instead of opening a panel: checking an
 * answer means looking from one to the other, and a panel covers the thing being checked.
 */
export function AnswerView({
  answer,
  documentHref,
}: {
  answer: AnswerState;
  documentHref?: DocumentHref;
}) {
  const id = useId();
  const [chosen, setChosen] = useState<number | null>(null);

  const cited = citedNumbers(answer.pieces);
  const citedSources = answer.sources.filter((source) => cited.has(source.number));
  const otherSources = answer.sources.filter((source) => !cited.has(source.number));
  const settled = answer.phase !== "searching" && answer.phase !== "writing";

  const passageId = (number: number) => `${id}-passage-${number}`;

  function open(number: number) {
    setChosen(number);

    const passage = document.getElementById(passageId(number));

    passage?.focus({ preventScroll: true });
    passage?.scrollIntoView({ block: "nearest" });
  }

  return (
    <div className="flex flex-col gap-6">
      {answer.outcome === "NotFound" ? (
        <Notice icon={SearchX} title="Your documents don't seem to cover this">
          Nothing in them answers it. Try other words, or upload something that does.
        </Notice>
      ) : (
        <AnswerText
          pieces={answer.pieces}
          sources={answer.sources}
          writing={!settled}
          onOpen={open}
        />
      )}

      {answer.outcome === "Uncited" ? (
        <Notice icon={TriangleAlert} title="Nothing in your documents backs this up" warning>
          The answer came without a source, so treat it as unconfirmed.
        </Notice>
      ) : null}

      {answer.phase === "interrupted" ? (
        <Notice icon={TriangleAlert} title="This answer is incomplete" warning>
          {answer.problem}
        </Notice>
      ) : null}

      {answer.phase === "stopped" ? (
        <p className="text-muted-foreground text-sm">You stopped this answer.</p>
      ) : null}

      {citedSources.length > 0 ? (
        <section className="flex flex-col gap-3">
          <h3 className="text-sm font-medium">Where this came from</h3>
          <ol className="flex flex-col gap-3">
            {citedSources.map((source) => (
              <li key={source.number}>
                <Passage
                  id={passageId(source.number)}
                  source={source}
                  chosen={chosen === source.number}
                  documentHref={documentHref}
                />
              </li>
            ))}
          </ol>
        </section>
      ) : null}

      {settled && otherSources.length > 0 ? (
        <details className="group">
          <summary className="text-muted-foreground hover:text-foreground focus-visible:ring-ring w-fit cursor-pointer rounded-sm text-sm focus-visible:ring-2 focus-visible:outline-none">
            {otherSources.length} more passage{otherSources.length === 1 ? "" : "s"} read
            {citedSources.length > 0 ? ", not used" : ""}
          </summary>
          <ol className="mt-3 flex flex-col gap-3">
            {otherSources.map((source) => (
              <li key={source.number}>
                <Passage
                  id={passageId(source.number)}
                  source={source}
                  documentHref={documentHref}
                />
              </li>
            ))}
          </ol>
        </details>
      ) : null}
    </div>
  );
}

function AnswerText({
  pieces,
  sources,
  writing,
  onOpen,
}: {
  pieces: AnswerPiece[];
  sources: AnswerSource[];
  writing: boolean;
  onOpen: (number: number) => void;
}) {
  const blocks = blocksOf(pieces);

  if (blocks.length === 0) {
    if (!writing) {
      return null;
    }

    const documents = new Set(sources.map((source) => source.documentId)).size;

    return (
      <p className="text-muted-foreground animate-pulse text-sm motion-reduce:animate-none">
        {sources.length > 0
          ? `Reading ${count(sources.length, "passage")} from ${count(documents, "document")}…`
          : "Searching your documents…"}
      </p>
    );
  }

  // Runs of items become one list, so a screen reader says how long it is.
  const groups: AnswerBlock[][] = [];

  for (const block of blocks) {
    const group = groups.at(-1);

    if (block.kind === "item" && group?.[0]?.kind === "item") {
      group.push(block);
    } else {
      groups.push([block]);
    }
  }

  const last = blocks.at(-1);

  const contents = (block: AnswerBlock) => (
    <>
      {block.pieces.map((piece, at) =>
        piece.kind === "text" ? (
          <Fragment key={at}>{piece.text}</Fragment>
        ) : (
          <CitationChip
            key={at}
            number={piece.number}
            source={sources.find((source) => source.number === piece.number)}
            onOpen={onOpen}
          />
        ),
      )}
      {writing && block === last ? (
        <span
          aria-hidden="true"
          className="bg-primary ml-0.5 inline-block h-[1em] w-0.5 translate-y-0.5 animate-pulse motion-reduce:animate-none"
        />
      ) : null}
    </>
  );

  return (
    <div className="text-reading flex max-w-(--container-reading) flex-col gap-3 text-pretty">
      {groups.map((group, index) =>
        group[0]?.kind === "item" ? (
          <ul key={index} className="marker:text-muted-foreground list-disc space-y-1.5 pl-5">
            {group.map((block, at) => (
              <li key={at}>{contents(block)}</li>
            ))}
          </ul>
        ) : (
          group.map((block, at) => <p key={`${index}-${at}`}>{contents(block)}</p>)
        ),
      )}
    </div>
  );
}

function CitationChip({
  number,
  source,
  onOpen,
}: {
  number: number;
  source: AnswerSource | undefined;
  onOpen: (number: number) => void;
}) {
  // Its document has been deleted since. The number stays, because the sentence was written with
  // it, but there is nothing left to open.
  if (!source) {
    return (
      <span className="text-muted-foreground mx-0.5 text-xs" title="This document was deleted">
        [{number}]
      </span>
    );
  }

  return (
    <button
      type="button"
      onClick={() => onOpen(number)}
      aria-label={`Source ${number}: ${source.documentName}${source.breadcrumb ? `, ${source.breadcrumb}` : ""}`}
      className="text-citation bg-citation-subtle hover:bg-citation hover:text-citation-foreground focus-visible:ring-ring relative mx-0.5 inline-flex h-5 min-w-5 -translate-y-px items-center justify-center rounded px-1 font-mono text-xs font-medium transition-colors after:absolute after:-inset-1 focus-visible:ring-2 focus-visible:outline-none"
    >
      {number}
    </button>
  );
}

function Passage({
  id,
  source,
  chosen = false,
  documentHref,
}: {
  id: string;
  source: AnswerSource;
  chosen?: boolean;
  documentHref: DocumentHref;
}) {
  return (
    <article
      id={id}
      tabIndex={-1}
      aria-label={`Source ${source.number}: ${source.documentName}`}
      className={cn(
        "border-border bg-card flex scroll-my-24 gap-3 rounded-lg border p-4 transition-colors focus-visible:outline-none",
        chosen && "border-citation ring-citation/30 ring-[3px]",
      )}
    >
      <span className="text-citation bg-citation-subtle flex h-5 min-w-5 shrink-0 items-center justify-center rounded px-1 font-mono text-xs font-medium">
        {source.number}
      </span>

      <div className="flex min-w-0 flex-1 flex-col gap-2">
        <p className="text-muted-foreground flex flex-wrap items-center gap-x-2 gap-y-1 text-xs">
          <span className="text-foreground inline-flex min-w-0 items-center gap-1.5 font-medium">
            <FileText className="size-3.5 shrink-0" aria-hidden="true" />
            {documentHref ? (
              <Link
                href={documentHref(source.documentId)}
                className="focus-visible:ring-ring truncate rounded-sm hover:underline focus-visible:ring-2 focus-visible:outline-none"
              >
                {source.documentName}
              </Link>
            ) : (
              <span className="truncate">{source.documentName}</span>
            )}
          </span>
          {source.breadcrumb ? <span>{source.breadcrumb}</span> : null}
          {source.pageNumber ? <span>page {source.pageNumber}</span> : null}
        </p>

        <blockquote className="text-sm leading-relaxed text-pretty whitespace-pre-line">
          {quoteOf(source)}
        </blockquote>
      </div>
    </article>
  );
}

function Notice({
  icon: Icon,
  title,
  warning = false,
  children,
}: {
  icon: React.ComponentType<{ className?: string }>;
  title: string;
  warning?: boolean;
  children: React.ReactNode;
}) {
  return (
    <div
      className={cn(
        "flex gap-3 rounded-lg border p-4 text-sm",
        warning ? "border-warning/40 bg-warning/10" : "border-border bg-muted",
      )}
    >
      <Icon
        className={cn("mt-0.5 size-4 shrink-0", warning ? "text-warning" : "text-muted-foreground")}
      />
      <div className="flex flex-col gap-0.5">
        <p className="font-medium">{title}</p>
        <p className="text-muted-foreground text-pretty">{children}</p>
      </div>
    </div>
  );
}

function count(quantity: number, noun: string): string {
  return `${quantity} ${noun}${quantity === 1 ? "" : "s"}`;
}
