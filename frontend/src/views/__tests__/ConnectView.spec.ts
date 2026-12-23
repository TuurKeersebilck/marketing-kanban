import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import ConnectView from "@/views/ConnectView.vue";
import { routes } from "@/router";
import { installAuthGuard } from "@/router/guards";
import { browser } from "@/lib/browser";
import { mcpService } from "@/services/mcp";
import { useAuthStore } from "@/stores/auth";

vi.mock("@/services/mcp", () => ({ mcpService: { consent: vi.fn(), decide: vi.fn() } }));

const QUERY = "?response_type=code&client_id=abc&redirect_uri=https%3A%2F%2Fclaude.ai%2Fcb&code_challenge=ch&code_challenge_method=S256&state=s%26t&resource=r";
const REQUEST = { responseType: "code", clientId: "abc", redirectUri: "https://claude.ai/cb", codeChallenge: "ch", codeChallengeMethod: "S256", state: "s&t", resource: "r" };

async function open() {
  setActivePinia(createPinia());
  const router = createRouter({ history: createMemoryHistory(), routes });
  await router.push(`/connect${QUERY}`);
  const wrapper = mount(ConnectView, { global: { plugins: [router] } });
  await flushPromises();
  return wrapper;
}

describe("connecting an AI assistant (#156)", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    vi.spyOn(browser, "assign").mockImplementation(() => {});
    vi.mocked(mcpService.consent).mockResolvedValue({ clientName: "Claude", redirectHost: "claude.ai", isThisComputer: false });
  });

  it("shows who asks and where access goes, with only reading chosen", async () => {
    vi.mocked(mcpService.decide).mockResolvedValue("https://claude.ai/cb?code=1");
    const wrapper = await open();

    expect(mcpService.consent).toHaveBeenCalledWith(REQUEST);
    expect(wrapper.get("h1").text()).toBe("Give claude.ai access?"); // the address, not the name it claims
    expect(wrapper.get("[data-testid=connect-name]").text()).toContain('calls itself "Claude"');
    expect(wrapper.get("[data-testid=connect-host]").text()).toBe("claude.ai");

    await wrapper.get("[data-testid=connect]").trigger("submit");
    await flushPromises();
    await wrapper.get("[data-testid=connect]").trigger("submit"); // the browser is already leaving

    expect(mcpService.decide).toHaveBeenCalledExactlyOnceWith(REQUEST, true, false);
    expect(browser.assign).toHaveBeenCalledExactlyOnceWith("https://claude.ai/cb?code=1");
  });

  it("says so when access goes to a program on this computer", async () => {
    vi.mocked(mcpService.consent).mockResolvedValue({ clientName: "Claude", redirectHost: "localhost", isThisComputer: true });
    const wrapper = await open();
    expect(wrapper.get("[data-testid=connect-host]").text()).toBe("localhost");
    expect(wrapper.get("[data-testid=connect-name]").text()).toContain("a program on the computer you are using now");
  });

  it("asks for changes only when chosen", async () => {
    vi.mocked(mcpService.decide).mockResolvedValue("https://claude.ai/cb?code=1");
    const wrapper = await open();
    await wrapper.get("[data-testid=connect-write]").setValue(true);
    await wrapper.get("[data-testid=connect]").trigger("submit");
    expect(mcpService.decide).toHaveBeenCalledWith(REQUEST, true, true);
  });

  it("Cancel tells the assistant no", async () => {
    vi.mocked(mcpService.decide).mockResolvedValue("https://claude.ai/cb?error=access_denied");
    const wrapper = await open();
    await wrapper.get("[data-testid=connect-deny]").trigger("click");
    await flushPromises();
    expect(mcpService.decide).toHaveBeenCalledWith(REQUEST, false, false);
    expect(browser.assign).toHaveBeenCalledWith("https://claude.ai/cb?error=access_denied");
  });

  it("a refused request shows why, with nothing to approve and nowhere sent", async () => {
    vi.mocked(mcpService.consent).mockRejectedValue(new Error("no"));
    const wrapper = await open();
    expect(wrapper.find("[data-testid=connect-error]").exists()).toBe(true);
    expect(wrapper.find("[data-testid=connect-approve]").exists()).toBe(false);
    expect(browser.assign).not.toHaveBeenCalled();
  });

  it("signing in first comes back with the whole request", async () => {
    setActivePinia(createPinia());
    const auth = useAuthStore();
    auth.checked = true;
    const router = createRouter({ history: createMemoryHistory(), routes });
    installAuthGuard(router);
    await router.push(`/connect${QUERY}`);
    expect(router.currentRoute.value.name).toBe("login");

    const back = router.resolve(router.currentRoute.value.query.redirect as string);
    expect(back.name).toBe("connect");
    expect(back.query).toMatchObject({ client_id: "abc", redirect_uri: "https://claude.ai/cb", state: "s&t" });
  });
});
