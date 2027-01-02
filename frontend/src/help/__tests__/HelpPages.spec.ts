import { flushPromises, mount, type VueWrapper } from "@vue/test-utils";
import { versionLabel } from "@/lib/version";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter, type Router } from "vue-router";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import App from "@/App.vue";
import { routes } from "@/router";
import { HELP_PAGES, HELP_SOURCES, HELP_TOPICS } from "@/help/topics";
import roles from "@/help/roles.json";

// The bell (#95) in the layout loads the inbox and opens the live connection: neither exists here.
vi.mock("@/services/inbox", () => ({
  inboxService: { get: vi.fn().mockResolvedValue({ items: [], unread: 0 }), read: vi.fn(), readAll: vi.fn() },
}));
vi.mock("@/services/live", async (orig) => ({ ...(await orig<typeof import("@/services/live")>()), watchInbox: () => () => {} }));
vi.mock("@/services/boards", async (orig) => ({
  ...(await orig<typeof import("@/services/boards")>()),
  boardService: { list: vi.fn().mockResolvedValue([]) },
}));
vi.mock("@/services/workspace", async (orig) => ({
  ...(await orig<typeof import("@/services/workspace")>()),
  workspaceService: { info: vi.fn().mockResolvedValue({ name: "Marketing Kanban", logoUrl: null }) },
}));

let wrapper: VueWrapper | undefined;
let router: Router;

async function settle() {
  await flushPromises();
  await vi.dynamicImportSettled();
  await flushPromises();
}

async function open(path: string) {
  wrapper?.unmount();
  const pinia = createPinia();
  setActivePinia(pinia);
  router = createRouter({ history: createMemoryHistory(), routes });
  await router.push(path);
  await router.isReady();
  wrapper = mount(App, { global: { plugins: [pinia, router] }, attachTo: document.body });
  await settle();
  return wrapper;
}

const helpTitle = () => wrapper!.find("[data-testid=help-title]").text();
const linksIn = (selector: string) =>
  wrapper!.findAll(`${selector} a[href]`).map((a) => a.attributes("href")!);

describe("in-app help (#65)", () => {
  beforeEach(() => {
    window.matchMedia = vi.fn().mockReturnValue({ matches: false, addEventListener: vi.fn(), removeEventListener: vi.fn() }) as never;
  });
  afterEach(() => {
    wrapper?.unmount();
    wrapper = undefined;
  });

  it("is linked from the sidebar", async () => {
    await open("/");
    await wrapper!.find("[data-testid=help-link]").trigger("click");
    await settle();

    expect(router.currentRoute.value.path).toBe("/help");
    expect(helpTitle()).toBe("Help");
    expect(linksIn("[data-testid=help-topics]")).toEqual(HELP_TOPICS.map((t) => `/help/${t.slug}`));
    // Which version runs, to give when asking about a problem (#167).
    expect(wrapper!.get("[data-testid=help-version]").text()).toBe(`Marketing Kanban version ${versionLabel}`);
    expect(wrapper!.get("[data-testid=help-licences]").attributes("href")).toBe("/licences.txt");
  });

  it.each(HELP_TOPICS.map((t) => [t.slug, t.title]))("%s opens with its content", async (slug, title) => {
    await open(`/help/${slug}`);

    expect(helpTitle()).toBe(title);
    expect(wrapper!.find("[data-testid=page-title]").text()).not.toBe("Not found");
    expect(wrapper!.find("article").text().length).toBeGreaterThan(200);
    // A page that forgets to import HelpLink still shows its text, but as a dead link.
    expect(wrapper!.find("article").element.querySelector("helplink")).toBeNull();
  });

  it("every link inside the help pages goes somewhere real", async () => {
    const targets = new Set<string>();
    for (const t of HELP_TOPICS) {
      await open(`/help/${t.slug}`);
      for (const href of linksIn("[data-testid=help]")) targets.add(href);
    }
    expect(targets.size).toBeGreaterThan(HELP_TOPICS.length);

    for (const href of targets) {
      const resolved = router.resolve(href);
      expect(resolved.name, href).not.toBe("not-found");
      if (resolved.name === "help" && resolved.params.topic) {
        await open(href); // a help page: it must open, not show "no help page here"
        expect(HELP_TOPICS.map((x) => x.title), href).toContain(helpTitle());
      }
    }
  }, 30_000); // opens every page: more than the default 5 s on a busy machine

  it("adds no main landmark or level-1 heading of its own (the layout has them)", async () => {
    await open("/help/boards");
    const help = wrapper!.find("[data-testid=help]");
    expect(help.findAll("main, h1")).toHaveLength(0);
    expect(document.querySelectorAll("h1")).toHaveLength(1);
  });

  it("opens the next topic at the top, not where the last one was scrolled to", async () => {
    await open("/help/boards");
    const main = document.querySelector("[data-testid=help]")!.closest("main")!; // the layout's scroller
    let top = 0; // jsdom doesn't scroll: keep the value so the page's reset shows
    Object.defineProperty(main, "scrollTop", { get: () => top, set: (v: number) => (top = v), configurable: true });
    top = 900;

    await wrapper!.find("[data-testid=help-next]").trigger("click");
    await settle();

    expect(helpTitle()).toBe(HELP_TOPICS[1].title);
    expect(top).toBe(0);
  });

  describe("Ask a question (#125)", () => {
    async function ask(question: string) {
      await wrapper!.find("[data-testid=help-ask-input]").setValue(question);
      await new Promise((r) => setTimeout(r, 200)); // the box waits for typing to pause
      await settle(); // the pages' text loads on the first question
      await settle();
    }

    it("answers from the help pages and opens the answer's section", async () => {
      await open("/help");
      await ask("who can edit tickets");

      const answers = wrapper!.findAll("[data-testid=help-answer]");
      expect(answers.length).toBeGreaterThan(0);
      expect(answers[0]!.text()).toContain("Edit, move, assign, label and archive tickets: Workspace Admin");
      expect(answers[0]!.attributes("href")).toBe("/help/roles#who-can-do-what");
      expect(answers[0]!.findAll("mark").map((m) => m.text())).toContain("Edit");

      await answers[0]!.trigger("click");
      await settle();
      expect(router.currentRoute.value.fullPath).toBe("/help/roles#who-can-do-what");
      expect(helpTitle()).toBe("Roles and permissions");
      expect(document.getElementById("who-can-do-what")?.tagName).toBe("H3");
      // The page shows, not the answers that led there.
      expect((wrapper!.find("[data-testid=help-ask-input]").element as HTMLInputElement).value).toBe("");
      expect(wrapper!.find("[data-testid=help-ask-results]").exists()).toBe(false);
    });

    it("Enter opens the first answer", async () => {
      await open("/help/boards");
      await ask("change my password");
      await wrapper!.find("[data-testid=help-ask-input]").trigger("keydown", { key: "Enter" });
      await settle();
      expect(router.currentRoute.value.fullPath).toBe("/help/roles#signing-in");
    });

    it("ignores a malformed section in the address", async () => {
      const errors: unknown[] = [];
      const onError = (e: ErrorEvent) => errors.push(e.error);
      window.addEventListener("error", onError);
      await open("/help/archive#%E0");
      window.removeEventListener("error", onError);
      expect(helpTitle()).toBe("Archive or delete");
      expect(errors).toEqual([]);
    });

    it("Enter right after typing opens the answer to what was typed, not to the text before", async () => {
      await open("/help");
      await ask("archive");
      await wrapper!.find("[data-testid=help-ask-input]").setValue("change my password");
      await wrapper!.find("[data-testid=help-ask-input]").trigger("keydown", { key: "Enter" });
      await settle();
      expect(router.currentRoute.value.fullPath).toBe("/help/roles#signing-in");
    });

    it("an answer on the address already open clears the box, so the page shows", async () => {
      await open("/help/roles#signing-in");
      await ask("change my password");
      await wrapper!.find("[data-testid=help-answer]").trigger("click");
      await settle();
      expect(router.currentRoute.value.fullPath).toBe("/help/roles#signing-in");
      expect(wrapper!.find("[data-testid=help-ask-results]").exists()).toBe(false);
    });

    it("says so when the help pages can't be loaded, and tries again on the next question", async () => {
      const original = HELP_SOURCES.boards;
      HELP_SOURCES.boards = () => Promise.reject(new Error("offline"));
      try {
        await open("/help");
        await ask("archive");
        expect(wrapper!.find("[data-testid=help-ask-failed]").exists()).toBe(true);
      } finally {
        HELP_SOURCES.boards = original;
      }
      await ask("archive a ticket");
      expect(wrapper!.find("[data-testid=help-ask-failed]").exists()).toBe(false);
      expect(wrapper!.findAll("[data-testid=help-answer]").length).toBeGreaterThan(0);
    });

    it("Enter in an empty box fetches nothing and goes nowhere", async () => {
      const original = HELP_SOURCES.boards;
      let fetched = 0;
      HELP_SOURCES.boards = () => {
        fetched++;
        return original();
      };
      try {
        await open("/help");
        await wrapper!.find("[data-testid=help-ask-input]").setValue("   ");
        await wrapper!.find("[data-testid=help-ask-input]").trigger("keydown", { key: "Enter" });
        await settle();
        expect(fetched).toBe(0);
        expect(router.currentRoute.value.fullPath).toBe("/help");
      } finally {
        HELP_SOURCES.boards = original;
      }
    });

    it("says so when nothing matches", async () => {
      await open("/help");
      await ask("xyzzy");
      expect(wrapper!.find("[data-testid=help-ask-none]").exists()).toBe(true);
      expect(wrapper!.findAll("[data-testid=help-answer]")).toHaveLength(0);
    });
  });

  it("shows an error with Try again when a page can't be loaded, not the last page's text", async () => {
    const original = HELP_PAGES.archive;
    HELP_PAGES.archive = () => Promise.reject(new Error("offline"));
    try {
      await open("/help/boards");
      await router.push("/help/archive");
      await settle();
      expect(helpTitle()).toBe("Archive or delete");
      expect(wrapper!.find("[data-testid=error-state]").exists()).toBe(true);
      expect(wrapper!.find("article").exists()).toBe(false);
    } finally {
      HELP_PAGES.archive = original;
    }
    await wrapper!.find("[data-testid=error-state] button").trigger("click");
    await settle();
    expect(wrapper!.find("article").text()).toContain("Auto-archive");
  });

  it("says so for a topic that doesn't exist", async () => {
    await open("/help/nothing-here");
    expect(helpTitle()).toBe("There is no help page here");
  });

  it("shows the whole role table", async () => {
    await open("/help/roles");
    const rows = wrapper!.findAll("[data-testid=roles-table] tbody tr").map((r) => r.attributes("data-permission"));
    expect(rows).toEqual(roles.rows.map((r) => r.permission));
  });
});
