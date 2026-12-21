import { api } from "./api";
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
};

/** My tasks for TanStack Query (#166): the page, Home's count and the router's early request share it. */
export const myTasksQuery = { queryKey: ["me", "tasks"] as const, queryFn: () => myTasksService.get() };
