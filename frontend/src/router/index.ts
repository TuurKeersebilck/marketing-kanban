import { createRouter, createWebHistory, type RouteRecordRaw } from "vue-router";
import AppLayout from "@/components/layout/AppLayout.vue";
import { installAuthGuard, loadComponents } from "./guards";
import { installLoadErrorHandler } from "./loadErrors";
import { APP_NAME } from "./title";
import { useAuthStore } from "@/stores/auth";
import { queryClient } from "@/lib/queryClient";
import { boardOverviewQuery } from "@/services/boards";
import { myTasksQuery } from "@/services/myTasks";

declare module "vue-router" {
  interface RouteMeta {
    /** Shown in the page header and the browser tab. */
    title?: string;
    /** Reachable without signing in. Everything else requires a session. */
    public?: boolean;
    /** Starts the page's requests as soon as the user is known, before its code has arrived (#166). */
    prefetch?: () => Promise<unknown>;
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
  // With Google sign-in (#200): what forgot and reset password are with passwords.
  {
    path: "/connect-link",
    name: "connect-link",
    component: () => import("@/views/ConnectLinkView.vue"),
    meta: { title: "Connect Google", public: true },
  },
  {
    path: "/connect-account",
    name: "connect-account",
    component: () => import("@/views/ConnectAccountView.vue"),
    meta: { title: "Connect Google", public: true },
  },
  // The workspace's own texts (#239), for anyone. Without one the page says so.
  { path: "/privacy", name: "privacy", component: () => import("@/views/LegalView.vue"), props: { kind: "privacy" }, meta: { title: "Privacy notice", public: true } },
  { path: "/terms", name: "terms", component: () => import("@/views/LegalView.vue"), props: { kind: "terms" }, meta: { title: "Terms of use", public: true } },
  // Where an AI assistant sends the browser to ask for access (#156). Needs a session: signing in comes back here.
  { path: "/connect", name: "connect", component: () => import("@/views/ConnectView.vue"), meta: { title: "Connect an AI assistant" } },
  {
    path: "/",
    component: AppLayout,
    children: [
      {
        path: "",
        name: "home",
        component: () => import("@/views/HomeView.vue"),
        meta: { title: "Home", prefetch: () => Promise.all([queryClient.prefetchQuery(boardOverviewQuery), queryClient.prefetchQuery(myTasksQuery)]) },
      },
      {
        path: "my-tasks",
        name: "my-tasks",
        component: () => import("@/views/MyTasksView.vue"),
        meta: { title: "My tasks", prefetch: () => queryClient.prefetchQuery(myTasksQuery) },
      },
      // The tickets of every board on their due date (#256); each board has its own as a tab.
      { path: "calendar", name: "calendar", component: () => import("@/views/CalendarView.vue"), meta: { title: "Calendar" } },
      {
        path: "import/trello",
        name: "import-trello",
        component: () => import("@/views/ImportTrelloView.vue"),
        meta: { title: "Import from Trello" },
        beforeEnter: () => useAuthStore().can("BoardCreate") || { name: "home" },
      },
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
        path: "settings/calendar",
        name: "settings-calendar",
        component: () => import("@/views/CalendarFeedView.vue"),
        meta: { title: "Calendar feed" },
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
        path: "settings/workspace/feedback",
        name: "settings-workspace-feedback",
        component: () => import("@/views/FeedbackView.vue"),
        meta: { title: "Feedback" },
        beforeEnter: workspaceSettingsOnly,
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
        // Same view again: the board's tickets on their due date (#256).
        path: "b/:prefix/calendar/:ticketKey([A-Za-z]{2,6}-\\d+)?",
        name: "board-calendar",
        component: () => import("@/views/BoardView.vue"),
        meta: { title: "Calendar" },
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
        // Same view again: what happened on the board, for Board Admins (#231, #232). Its tickets open over it.
        path: "b/:prefix/activity/:ticketKey([A-Za-z]{2,6}-\\d+)?",
        name: "board-activity",
        component: () => import("@/views/BoardView.vue"),
        meta: { title: "Board activity" },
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

const MAIN_PAGES = ["home", "my-tasks", "board"];

/** A while after the first page is up, then when the browser has nothing to do: never competing with it. */
function whenIdle(task: () => void) {
  setTimeout(() => {
    if ("requestIdleCallback" in window) window.requestIdleCallback(task, { timeout: 4000 });
    else task();
  }, 2000);
}

export function createAppRouter() {
  const router = createRouter({ history: createWebHistory(), routes });
  installAuthGuard(router);
  installLoadErrorHandler(router);
  router.afterEach((to) => {
    document.title = to.meta.title ? `${to.meta.title} · ${APP_NAME}` : APP_NAME;
  });
  // After the first page someone signed in sees (also right after signing in), once the browser has
  // nothing to do: the code of the pages people go to most, so the first click on them doesn't wait (#166).
  let mainPagesLoading = false;
  router.afterEach((to) => {
    if (mainPagesLoading || to.meta.public || !useAuthStore().isSignedIn) return;
    mainPagesLoading = true;
    whenIdle(() => {
      for (const record of router.getRoutes()) if (MAIN_PAGES.includes(String(record.name))) loadComponents([record]);
    });
  });
  return router;
}
