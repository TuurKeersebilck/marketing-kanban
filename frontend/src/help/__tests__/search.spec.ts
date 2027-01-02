import { beforeAll, describe, expect, it } from "vitest";
import { HELP_SOURCES, HELP_TOPICS } from "@/help/topics";
import { roleSentences } from "@/help/roleRows";
import { createHelpSearch, headingAnchor, passagesOf, stem } from "@/help/search";

const page = `<script setup lang="ts">import X from "./X.vue";</script>
<template>
  <p>Intro about <strong>boards</strong>.</p>
  <h3>Archive or delete?</h3>
  <ul>
    <li>Archive a ticket to hide it.<ul><li>A nested item.</li></ul></li>
    <li>Delete removes it for good.</li>
  </ul>
  <h3>Who can do what</h3>
  <RolesTable />
  <p>After the table.</p>
</template>`;

describe("help search (#125): reading a page", () => {
  it("makes one passage per paragraph and list item, under its heading, with the heading's anchor", () => {
    const passages = passagesOf("archive", "Archive or delete", page, { rolestable: () => ["Create boards: Workspace Admin."] });
    expect(passages.map((p) => [p.anchor, p.text])).toEqual([
      [null, "Intro about boards."],
      ["archive-or-delete", "Archive a ticket to hide it."],
      ["archive-or-delete", "A nested item."],
      ["archive-or-delete", "Delete removes it for good."],
      ["who-can-do-what", "Create boards: Workspace Admin."],
      ["who-can-do-what", "After the table."],
    ]);
    // Rows of an expanded component are separate answers; the rest of a section shares one key.
    expect(new Set(passages.map((p) => p.section)).size).toBe(4);
  });

  it("gives headings plain ids", () => {
    expect(headingAnchor("Archive or delete?")).toBe("archive-or-delete");
    expect(headingAnchor("Changing, pausing and deleting")).toBe("changing-pausing-and-deleting");
  });

  it("treats a word's forms as one word", () => {
    for (const forms of [
      ["archive", "archived", "archiving", "archives"],
      ["ticket", "tickets", "ticket's"],
      ["reply", "replies"],
      ["drag", "dragging", "dragged", "drags"],
      ["stop", "stopped", "stopping"],
      ["fill", "filled", "filling"],
      ["staff", "staffed", "staffing"],
      ["add", "added", "adding"],
    ]) {
      expect(new Set(forms.map(stem)).size, forms.join()).toBe(1);
    }
  });
});

describe("help search (#125): answering", () => {
  const search = createHelpSearch(
    passagesOf("archive", "Archive or delete", page, { rolestable: () => ["Create boards: Workspace Admin."] }),
  );

  it("finds by synonyms and other word forms, and marks the matching words", () => {
    const [best] = search.ask("How do I hide a card?");
    expect(best!.passage.text).toBe("Archive a ticket to hide it.");
    expect(best!.parts.filter((p) => p.hit).map((p) => p.text)).toEqual(["Archive", "ticket", "hide"]);
  });

  it("returns nothing for a question of only filler words or unknown words", () => {
    expect(search.ask("how do I")).toEqual([]);
    expect(search.ask("xyzzy")).toEqual([]);
  });
});

describe("help search (#125): questions over the real help pages", () => {
  let search: ReturnType<typeof createHelpSearch>;
  beforeAll(async () => {
    const pages = await Promise.all(
      HELP_TOPICS.map(async (t) => passagesOf(t.slug, t.title, (await HELP_SOURCES[t.slug]()).default, { rolestable: roleSentences })),
    );
    search = createHelpSearch(pages.flat());
  });

  // The first answer must come from this section. A failure after a help text change may only mean
  // the question needs another expected section: check the answer reads right before changing it.
  it.each([
    ["How do I archive a ticket?", "archive#"],
    ["change my password", "roles#signing-in"],
    ["how do I sign out", "roles#signing-out"],
    ["dark mode", "roles#light-or-dark-mode"],
    ["change the logo", "roles#the-workspace-s-name-logo-and-timezone"],
    ["send a test email", "notifications#for-workspace-admins-defaults-and-a-test-email"],
    ["create a new board", "boards#creating-a-board"],
    ["where are the board settings", "boards#opening-the-board-settings"],
    ["leave a board", "boards#members-and-leaving-a-board"],
    ["can I create templates", "boards#description-templates"],
    ["add a profile picture", "roles#your-account"],
    ["who can create a board", "boards#creating-a-board"],
    ["who can edit tickets", "roles#who-can-do-what"],
    ["turn off notifications", "notifications#choosing-what-you-get"],
    ["repeat a task every week", "recurring#"],
    ["invite someone", "roles#inviting-people"],
    ["what does done mean", "boards#what-done-means"],
    ["tag a ticket", "finding#labels"],
    ["save my filters", "finding#saved-filters"],
    ["rename a saved filter", "finding#saved-filters"],
    ["see my due dates in google calendar", "finding#your-due-dates-in-your-own-calendar"],
    ["my calendar feed stopped", "finding#your-due-dates-in-your-own-calendar"],
    ["sync with outlook", "finding#your-due-dates-in-your-own-calendar"],
    ["can I use it on my phone", "backlog#on-a-phone"],
    ["hide old tickets automatically", "archive#auto-archive"],
    ["filter by person", "finding#filters"],
    ["mention a colleague", "writing#comments"],
    ["dragging tickets between columns", "backlog#"],
    ["preview a pdf without downloading", "writing#attachments"],
  ])("%s → %s", (question, expected) => {
    const answers = search.ask(question);
    expect(answers.length).toBeGreaterThan(0);
    expect(answers.length).toBeLessThanOrEqual(3);
    expect(answers[0]!.passage.section.startsWith(expected), answers[0]!.passage.text).toBe(true);
  });

  it("reads the pages' sources cleanly: only components it knows, no template syntax in the answers", async () => {
    // A new component in a help page needs its text in passagesOf's expand list (like the role
    // table), or its text can't be found; links only wrap words that are read as they are.
    const known = new Set(["RouterLink", "HelpLink", "RolesTable"]);
    for (const t of HELP_TOPICS) {
      const template = (await HELP_SOURCES[t.slug]()).default.split("<template>")[1]!;
      for (const [, name] of template.matchAll(/<([A-Z][A-Za-z]+)/g)) expect(known, `${t.slug}: <${name}>`).toContain(name);
      expect(template, t.slug).not.toMatch(/\{\{|\sv-(if|for|show)=/);
    }
    for (const a of search.ask("ticket board column label comment file email role", 200)) {
      expect(a.passage.text).not.toMatch(/[<>{}]|\bv-\w+=/);
    }
  });

  it("gives every heading on a page its own anchor, so a link can't land on the wrong section", async () => {
    for (const t of HELP_TOPICS) {
      const source = (await HELP_SOURCES[t.slug]()).default;
      const anchors = [...source.matchAll(/<h3>(.*?)<\/h3>/g)].map((m) => headingAnchor(m[1]!));
      expect(anchors.length, t.slug).toBeGreaterThan(0);
      expect(new Set(anchors).size, t.slug).toBe(anchors.length);
    }
  });
});
