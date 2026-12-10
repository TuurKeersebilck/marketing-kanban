import { defineStore } from "pinia";
import { ref } from "vue";

export interface BoardSummary {
  id: string;
  name: string;
  prefix: string;
}

/**
 * Workspace branding and the boards the user can access, as shown in the sidebar.
 * Placeholder data until workspace settings (#11) and boards (#12) exist.
 */
export const useWorkspaceStore = defineStore("workspace", () => {
  const name = ref("Marketing Kanban");
  const logoUrl = ref<string | null>(null);
  const boards = ref<BoardSummary[]>([]);
  const boardsLoading = ref(false);

  return { name, logoUrl, boards, boardsLoading };
});
