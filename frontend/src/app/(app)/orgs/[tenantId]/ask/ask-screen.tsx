"use client";

import { useCallback } from "react";
import Link from "next/link";
import { Hourglass, Upload } from "lucide-react";
import { OrganizationGate } from "@/components/app/organization-gate";
import { Card, EmptyState, Page, PageHeader } from "@/components/app/page-shell";
import { AnswerView } from "@/components/questions/answer-view";
import { AskPanel } from "@/components/questions/ask-panel";
import { Alert } from "@/components/ui/alert";
import { buttonClasses } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { getTenantUsage } from "@/lib/api/documents";
import type { Organization } from "@/lib/api/me";
import { askQuestion, listQuestions, type PastQuestion } from "@/lib/api/questions";
import { useOrganizations } from "@/lib/auth/use-organizations";
import { piecesOf } from "@/lib/questions/answer";
import { useAsyncData } from "@/lib/use-async-data";

export function AskScreen() {
  return (
    <OrganizationGate>
      <Ask />
    </OrganizationGate>
  );
}

function Ask() {
  const { active } = useOrganizations();

  // Keyed, so switching organization starts clean rather than leaving one organization's answer
  // on screen under another's name.
  return active ? <AskFor key={active.id} organization={active} /> : null;
}

function AskFor({ organization }: { organization: Organization }) {
  const { id, name } = organization;

  const loadUsage = useCallback(() => getTenantUsage(id), [id]);
  const { data: usage, error } = useAsyncData(loadUsage);

  const loadHistory = useCallback(() => listQuestions(id), [id]);
  const { data: history, reload: reloadHistory } = useAsyncData(loadHistory);

  const ask = useCallback(
    (text: string, signal: AbortSignal) => askQuestion(id, text, signal),
    [id],
  );

  const documentHref = useCallback(
    (documentId: string) => `/orgs/${id}/documents/${documentId}`,
    [id],
  );

  return (
    <Page>
      <PageHeader
        title="Ask"
        description={`Answers come only from the documents in ${name}, and show the passage they came from.`}
      />

      {error ? <Alert tone="error">{error}</Alert> : null}

      {!usage ? (
        error ? null : (
          <Skeleton className="h-20 w-full rounded-xl" />
        )
      ) : usage.readyDocumentCount > 0 ? (
        <AskPanel ask={ask} documentHref={documentHref} onSettled={reloadHistory} />
      ) : (
        <Card>
          {usage.documentCount > usage.failedDocumentCount ? (
            <EmptyState
              icon={Hourglass}
              title="Your documents are still being read"
              description="You can ask as soon as the first one is ready. That usually takes under a minute."
              action={
                <Link
                  href={`/orgs/${id}/documents`}
                  className={buttonClasses({ variant: "secondary", size: "sm" })}
                >
                  See progress
                </Link>
              }
            />
          ) : (
            <EmptyState
              icon={Upload}
              title="Nothing to ask yet"
              description="Upload a PDF, Word document, Markdown or text file and ask about what's in it."
              action={
                <Link href={`/orgs/${id}/documents`} className={buttonClasses({ size: "sm" })}>
                  Upload a document
                </Link>
              }
            />
          )}
        </Card>
      )}

      {history && history.length > 0 ? (
        <History questions={history} documentHref={documentHref} />
      ) : null}
    </Page>
  );
}

function History({
  questions,
  documentHref,
}: {
  questions: PastQuestion[];
  documentHref: (documentId: string) => string;
}) {
  return (
    <section className="border-border flex flex-col gap-3 border-t pt-8">
      <div className="flex flex-col gap-1">
        <h2 className="text-sm font-medium">Your recent questions</h2>
        <p className="text-muted-foreground text-xs">Only you can see these.</p>
      </div>

      <ul className="divide-border flex flex-col divide-y">
        {questions.map((question) => (
          <li key={question.id}>
            <details className="group">
              <summary className="hover:text-primary focus-visible:ring-ring flex cursor-pointer items-baseline justify-between gap-4 rounded-sm py-3 text-sm focus-visible:ring-2 focus-visible:outline-none">
                <span className="min-w-0 text-pretty">{question.text}</span>
                <time
                  dateTime={question.askedAt}
                  className="text-muted-foreground shrink-0 text-xs"
                >
                  {new Date(question.askedAt).toLocaleDateString(undefined, {
                    day: "numeric",
                    month: "short",
                  })}
                </time>
              </summary>
              <div className="pt-2 pb-6">
                <AnswerView
                  answer={{
                    phase: "finished",
                    sources: question.sources,
                    pieces: piecesOf(question.answer ?? ""),
                    outcome: question.outcome,
                    problem: null,
                  }}
                  documentHref={documentHref}
                />
              </div>
            </details>
          </li>
        ))}
      </ul>
    </section>
  );
}
