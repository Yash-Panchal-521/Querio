import type { Metadata } from "next";
import { AskScreen } from "./ask-screen";

export const metadata: Metadata = { title: "Ask" };

export default function AskPage() {
  return <AskScreen />;
}
