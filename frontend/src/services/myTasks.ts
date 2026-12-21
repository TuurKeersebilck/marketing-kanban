import { api } from "./api";
import { loadPageData, PAGE_KEYS } from "@/lib/pageData";
import type { Column } from "./boards";
import type { Ticket } from "./tickets";

/** A board on My tasks: its columns for the status picker, and whether you may move its tickets. */
export interface MyTasksBoard {
  id: string;
  name: string;
  prefix: string;
  columns: Column[];
  canEdit: boolean;
}

export interface MyTasks {
  boards: MyTasksBoard[];
  /** Open tickets assigned to you, soonest due first, undated last. */
  tickets: Ticket[];
}

export const myTasksService = {
  async get(): Promise<MyTasks> {
    return (await api.get<MyTasks>("/me/tasks")).data;
  },
  /** The same, shared with a request already running for it (the router may have started one, #166). */
  load(options: { fresh?: boolean } = {}): Promise<MyTasks> {
    return loadPageData(PAGE_KEYS.myTasks, () => myTasksService.get(), options);
  },
};
