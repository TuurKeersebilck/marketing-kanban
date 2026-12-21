import { createRouter, createWebHistory, type RouteRecordRaw } from "vue-router";
import AppLayout from "@/components/layout/AppLayout.vue";
import { installAuthGuard } from "./guards";
import { APP_NAME } from "./title";
import { useAuthStore } from "@/stores/auth";

declare module "vue-router" {
  interface RouteMeta {
    /** Shown in the page header and the browser tab. */
    title?: string;
    /** Reachable without signing in. Everything else requires a session. */
    public?: boolean;
  }
}

/** The workspace's settings pages: without the permission you land on your own profile instead. */
const workspaceSettingsOnly = () => useAuthStore().can("WorkspaceManageSettings") || { name: "settings-account" as const };

export const routes: RouteRecordRaw[] = [
  {
    path: "/login",
    name: "login",
    component: () => import("@/views/LoginView.vue"),
    meta: { title: "Sign in", public: true },
  },
  { path: "/invite", name: "invite", component: () => import("@/views/AcceptInviteView.vue"), meta: { title: "Join", public: true } },
  {
    path: "/forgot-password",
    name: "forgot-password",
    component: () => import("@/views/ForgotPasswordView.vue"),
    meta: { title: "Forgot password", public: true },
  },
  {
    path: "/reset-password",
    name: "reset-password",
    component: () => import("@/views/ResetPasswordView.vue"),
    meta: { title: "New password", public: true },
  },
  // Where an AI assistant sends the browser to ask for access (#156). Needs a session: signing in comes back here.
  { path: "/connect", name: "connect", component: () => import("@/views/ConnectView.vue"), meta: { title: "Connect an AI assistant" } },
  {
    path: "/",
    component: AppLayout,
    children: [
      { path: "", name: "home", component: () => import("@/views/HomeView.vue"), meta: { title: "Home" } },
      { path: "my-tasks", name: "my-tasks", component: () => import("@/views/MyTasksView.vue"), meta: { title: "My tasks" } },
      { path: "help/:topic?", name: "help", component: () => import("@/views/HelpView.vue"), meta: { title: "Help" } },
      // Settings (#164): your own pages for everyone, the workspace's for those allowed to change them.
      // /settings itself was the admins' General page: it still opens the first page you can use.
      {
        path: "settings",
        name: "settings",
        // Never shown: beforeEnter always moves on. Not a redirect, because those run before the auth guard
        // has loaded who is signed in.
        component: () => import("@/views/AccountView.vue"),
        beforeEnter: () => ({ name: useAuthStore().can("WorkspaceManageSettings") ? "settings-workspace" : "settings-account" }),
      },
      { path: "settings/account", name: "settings-account", component: () => import("@/views/AccountView.vue"), meta: { title: "Profile" } },
      {
        path: "settings/notifications",
        name: "settings-notifications",
        component: () => import("@/views/NotificationsView.vue"),
        meta: { title: "Notifications" },
      },
      {
        path: "settings/assistants",
        name: "settings-assistants",
        component: () => import("@/views/AssistantsView.vue"),
        meta: { title: "AI assistants" },
      },
      {
        path: "settings/workspace",
        name: "settings-workspace",
        component: () => import("@/views/SettingsView.vue"),
        meta: { title: "Workspace" },
        beforeEnter: workspaceSettingsOnly,
      },
      { path: "settings/users", name: "settings-users", component: () => import("@/views/UsersView.vue"), meta: { title: "Users" } },
      {
        path: "settings/workspace/notifications",
        name: "settings-workspace-notifications",
        component: () => import("@/views/WorkspaceNotificationsView.vue"),
        meta: { title: "Workspace notifications" },
        beforeEnter: workspaceSettingsOnly,
      },
      {
        path: "settings/workspace/assistants",
        name: "settings-workspace-assistants",
        component: () => import("@/views/WorkspaceAssistantsView.vue"),
        meta: { title: "Workspace AI assistants" },
        // The switch needs the settings permission, the list of connections the users permission: either opens it.
        beforeEnter: () => useAuthStore().can("WorkspaceManageSettings") || useAuthStore().can("WorkspaceManageUsers") || { name: "settings-account" },
      },
      {
        // The ticket key is optional: /b/MKT is the board, /b/MKT/MKT-012 the board with that ticket open.
        path: "b/:prefix/:ticketKey([A-Za-z]{2,6}-\\d+)?",
        name: "board",
        component: () => import("@/views/BoardView.vue"),
        meta: { title: "Board" },
      },
      {
        // Same view as the board (tickets stay loaded when switching tabs), showing the Backlog column.
        path: "b/:prefix/backlog/:ticketKey([A-Za-z]{2,6}-\\d+)?",
        name: "board-backlog",
        component: () => import("@/views/BoardView.vue"),
        meta: { title: "Backlog" },
      },
      {
        // Same view again: the board's archived tickets, opening read-only in the panel.
        path: "b/:prefix/archived/:ticketKey([A-Za-z]{2,6}-\\d+)?",
        name: "board-archived",
        component: () => import("@/views/BoardView.vue"),
        meta: { title: "Archived tickets" },
      },
      {
        // Same view again: the board's recurring ticket templates.
        path: "b/:prefix/recurring",
        name: "board-recurring",
        component: () => import("@/views/BoardView.vue"),
        meta: { title: "Recurring tickets" },
      },
      {
        path: "b/:prefix/settings",
        name: "board-settings",
        component: () => import("@/views/BoardSettingsView.vue"),
        meta: { title: "Board settings" },
      },
      {
        path: "boards/archived",
        name: "archived-boards",
        component: () => import("@/views/ArchivedBoardsView.vue"),
        meta: { title: "Archived boards" },
      },
      { path: ":pathMatch(.*)*", name: "not-found", component: () => import("@/views/NotFoundView.vue"), meta: { title: "Not found" } },
    ],
  },
];

export { APP_NAME };

export function createAppRouter() {
  const router = createRouter({ history: createWebHistory(), routes });
  installAuthGuard(router);
  router.afterEach((to) => {
    document.title = to.meta.title ? `${to.meta.title} · ${APP_NAME}` : APP_NAME;
  });
  return router;
}
