import { flushPromises, mount, type VueWrapper } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter, type Router } from "vue-router";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import App from "@/App.vue";
import { routes } from "@/router";
import { HELP_TOPICS } from "@/help/topics";
import roles from "@/help/roles.json";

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
  });

  it.each(HELP_TOPICS.map((t) => [t.slug, t.title]))("%s opens with its content", async (slug, title) => {
    await open(`/help/${slug}`);

    expect(helpTitle()).toBe(title);
    expect(wrapper!.find("[data-testid=page-title]").text()).not.toBe("Not found");
    expect(wrapper!.find("article").text().length).toBeGreaterThan(200);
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
