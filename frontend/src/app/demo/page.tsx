import type { Metadata } from "next";
import { DemoScreen } from "./demo-screen";

export const metadata: Metadata = {
  title: "Demo",
  description:
    "Ask a set of sample documents a question and see the passage each answer came from.",
};

export default function DemoPage() {
  return <DemoScreen />;
}
