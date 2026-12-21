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
      {
        path: "settings",
        name: "settings",
        component: () => import("@/views/SettingsView.vue"),
        meta: { title: "Settings" },
        // General is the admins' page; everyone else starts on their own account.
        beforeEnter: () => useAuthStore().can("WorkspaceManageSettings") || { name: "settings-account" },
      },
      { path: "settings/account", name: "settings-account", component: () => import("@/views/AccountView.vue"), meta: { title: "Account" } },
      { path: "settings/users", name: "settings-users", component: () => import("@/views/UsersView.vue"), meta: { title: "Users" } },
      {
        path: "settings/notifications",
        name: "settings-notifications",
        component: () => import("@/views/NotificationsView.vue"),
        meta: { title: "Notifications" },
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
