"use client";

import { useEffect, useState } from "react";
import Link from "next/link";
import { FileText } from "lucide-react";
import { Page, PageHeader } from "@/components/app/page-shell";
import { QuerioMark } from "@/components/brand/querio-mark";
import { AskPanel } from "@/components/questions/ask-panel";
import { ThemeToggle } from "@/components/theme-toggle";
import { Alert } from "@/components/ui/alert";
import { buttonClasses } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { askDemoQuestion, getDemo } from "@/lib/api/questions";
import { useAsyncData } from "@/lib/use-async-data";

/** A free server that has gone to sleep takes this long to look broken. */
const PATIENCE_MS = 4_000;

/** Asking without an account, of one organization chosen on the server. */
export function DemoScreen() {
  const { data: demo, error } = useAsyncData(getDemo);
  const waking = useTakingLong(!demo && !error);

  return (
    <div className="flex min-h-full flex-1 flex-col">
      <header className="flex items-center justify-between gap-4 px-6 py-5">
        <Link href="/" className="flex items-center gap-2">
          <QuerioMark className="size-6" />
          <span className="font-semibold tracking-tight">Querio</span>
        </Link>
        <div className="flex items-center gap-2">
          {/* On a phone it follows the system setting; there is no room for both. */}
          <div className="hidden sm:block">
            <ThemeToggle />
          </div>
          <Link href="/sign-up" className={buttonClasses({ variant: "secondary", size: "sm" })}>
            Use your own documents
          </Link>
        </div>
      </header>

      <Page>
        <PageHeader
          title="Ask the sample documents"
          description="Every answer shows the passage it came from. If the documents don't say, it tells you so."
        />

        {error ? (
          <Alert tone="error" title="The demo isn't available right now">
            {error}
          </Alert>
        ) : null}

        {!demo && !error ? (
          <div className="flex flex-col gap-3">
            <Skeleton className="h-20 w-full rounded-xl" />
            <p role="status" className="text-muted-foreground text-sm">
              {waking
                ? "Waking the server up. It sleeps when nobody is using it, and the first visit can take a minute."
                : ""}
            </p>
          </div>
        ) : null}

        {demo ? (
          <>
            <ul className="text-muted-foreground flex flex-wrap gap-x-5 gap-y-2 text-sm">
              {demo.documents.map((name) => (
                <li key={name} className="flex items-center gap-1.5">
                  <FileText className="size-4 shrink-0" aria-hidden="true" />
                  {name}
                </li>
              ))}
            </ul>

            <AskPanel
              ask={askDemoQuestion}
              suggestions={demo.suggestedQuestions}
              note="Please don't type anything private. Questions go to Google's free AI service, and Google may use them to improve its products."
            />
          </>
        ) : null}
      </Page>
    </div>
  );
}

function useTakingLong(waiting: boolean): boolean {
  const [long, setLong] = useState(false);

  useEffect(() => {
    if (!waiting) {
      return;
    }

    const timer = setTimeout(() => setLong(true), PATIENCE_MS);

    return () => clearTimeout(timer);
  }, [waiting]);

  return waiting && long;
}
