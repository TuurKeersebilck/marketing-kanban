import { describe, expect, it, vi } from "vitest";
import { mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { ref } from "vue";
import BoardSettingsView from "@/views/BoardSettingsView.vue";
import type { Board, BoardPermission } from "@/services/boards";

const board = ref<Board | null>(null);
vi.mock("vue-router", () => ({
  useRoute: () => ({ params: { prefix: "SOC" }, fullPath: "/b/SOC/settings" }),
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
  RouterLink: { template: "<a><slot /></a>" },
}));
vi.mock("@/composables/useBoard", () => ({
  useBoard: () => ({
    board,
    loading: ref(false),
    notFound: ref(false),
    error: ref(null),
    load: vi.fn(),
    apply: vi.fn(),
    can: (p: BoardPermission) => board.value?.permissions.includes(p) ?? false,
  }),
}));
vi.mock("@/composables/usePageTitle", () => ({ usePageTitle: vi.fn() }));
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success: vi.fn(), error: vi.fn() }) }));

function mountWith(permissions: BoardPermission[], prefixLocked = false) {
  setActivePinia(createPinia());
  board.value = { id: "b1", name: "Social", prefix: "SOC", isArchived: false, prefixLocked, permissions, columns: [] };
  return mount(BoardSettingsView, {
    global: { stubs: { BoardColumnsSection: true, BoardMembersSection: true } },
  });
}

describe("BoardSettingsView prefix field", () => {
  it("is locked for a Board Admin, who is told only Workspace Admins can change it", () => {
    const wrapper = mountWith(["BoardView", "BoardManage", "BoardManageMembers"]);
    expect(wrapper.get("[data-testid=board-prefix-input]").attributes("disabled")).toBeDefined();
    expect(wrapper.get("[data-testid=prefix-admin-only]").text()).toContain("Only Workspace Admins");
    expect(wrapper.get("[data-testid=board-name-input]").attributes("disabled")).toBeUndefined();
  });

  it("is editable with BoardChangePrefix until the board is locked", () => {
    const open = mountWith(["BoardView", "BoardManage", "BoardChangePrefix"]);
    expect(open.get("[data-testid=board-prefix-input]").attributes("disabled")).toBeUndefined();
    expect(open.find("[data-testid=prefix-admin-only]").exists()).toBe(false);

    const locked = mountWith(["BoardView", "BoardManage", "BoardChangePrefix"], true);
    expect(locked.get("[data-testid=board-prefix-input]").attributes("disabled")).toBeDefined();
    expect(locked.find("[data-testid=prefix-locked]").exists()).toBe(true);
  });
});
