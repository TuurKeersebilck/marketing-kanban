import { describe, expect, it } from "vitest";
import { feedbackText } from "@/lib/feedback";

describe("feedbackText (#198)", () => {
  it("has every answer under its question, and not who sent it", () => {
    const text = feedbackText({
      id: "r1", type: "Problem", summary: "Filter stays empty", reporter: "Bea Peeters", createdAt: "2026-12-23T10:00:00Z", isDone: false, appVersion: "0.12.0",
      answers: [
        { question: "Did", text: "Opened SOC\nand filtered" }, { question: "Expected", text: "Three tickets" }, { question: "Happened", text: "<b>None</b>" },
        { question: "Frequency", text: "Every time" }, { question: "Impact", text: "Reloading helps" },
      ],
    });
    expect(text).toBe(`Problem: Filter stays empty

What they did:
Opened SOC
and filtered

What they expected:
Three tickets

What happened:
<b>None</b>

How often:
Every time

How much it gets in the way:
Reloading helps

App version 0.12.0, reported on 2026-12-23`);
    expect(text).not.toContain("Bea");
  });
});
