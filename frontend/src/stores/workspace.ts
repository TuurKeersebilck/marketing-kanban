import { defineStore } from "pinia";
import { ref } from "vue";
import { workspaceService, type WorkspaceInfo } from "@/services/workspace";

export interface BoardSummary {
  id: string;
  name: string;
  prefix: string;
}

/**
 * Workspace branding (also before signing in) and the boards the user can access, as shown in
 * the sidebar. Boards are placeholder data until boards (#12) exist.
 */
export const useWorkspaceStore = defineStore("workspace", () => {
  const name = ref("Marketing Kanban");
  const logoUrl = ref<string | null>(null);
  const boards = ref<BoardSummary[]>([]);
  const boardsLoading = ref(false);

  /** Never throws: on failure the default name stays, which is fine for branding. */
  async function loadInfo() {
    try {
      setInfo(await workspaceService.info());
    } catch {
      // Keep the defaults.
    }
  }

  function setInfo(info: WorkspaceInfo) {
    name.value = info.name;
    logoUrl.value = info.logoUrl;
  }

  return { name, logoUrl, boards, boardsLoading, loadInfo, setInfo };
});
