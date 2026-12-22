import { describe, expect, it } from "vitest";
import { HELP_SOURCES, HELP_TOPICS } from "@/help/topics";
import { roleSentences } from "@/help/roleRows";
import roles from "@/help/roles.json";
import { passagesOf } from "@/help/search";

/**
 * AI assistants answer questions about the app from the help pages (#179). The API has no access to the
 * frontend's files, so the pages' text is kept there as help.json. This test makes that file: after changing
 * a help page, run `npx vitest run src/help -u` and commit it.
 */
describe("the help text for AI assistants (#179)", () => {
  it("is the text of the help pages", async () => {
    const topics = await Promise.all(
      HELP_TOPICS.map(async ({ slug, title, summary }) => {
        const lines: string[] = [];
        let heading: string | null = null;
        for (const p of passagesOf(slug, title, (await HELP_SOURCES[slug]()).default, { rolestable: roleSentences })) {
          if (p.heading !== heading) lines.push(`## ${(heading = p.heading)}`);
          lines.push(p.text);
        }
        return { topic: slug, title, summary, text: lines.join("\n") };
      }),
    );
    for (const t of topics) expect(t.text.length, t.topic).toBeGreaterThan(200);

    const sentences = roleSentences();
    const permissions = Object.fromEntries(roles.rows.map((r, i) => [r.permission, { label: r.label, whoCan: sentences[i] }]));

    await expect(`${JSON.stringify({ topics, permissions }, null, 2)}\n`).toMatchFileSnapshot(
      "../../../../backend/src/MarketingKanban.Api/Mcp/help.json",
    );
  });
});
