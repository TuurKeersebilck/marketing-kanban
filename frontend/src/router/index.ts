import { createRouter, createWebHistory, type RouteRecordRaw } from "vue-router";
import AppLayout from "@/components/layout/AppLayout.vue";
import { installAuthGuard } from "./guards";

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
  {
    path: "/",
    component: AppLayout,
    children: [
      { path: "", name: "home", component: () => import("@/views/HomeView.vue"), meta: { title: "Home" } },
      { path: "settings", name: "settings", component: () => import("@/views/SettingsView.vue"), meta: { title: "Settings" } },
      { path: "settings/users", name: "settings-users", component: () => import("@/views/UsersView.vue"), meta: { title: "Users" } },
      { path: ":pathMatch(.*)*", name: "not-found", component: () => import("@/views/NotFoundView.vue"), meta: { title: "Not found" } },
    ],
  },
];

export const APP_NAME = "Marketing Kanban";

export function createAppRouter() {
  const router = createRouter({ history: createWebHistory(), routes });
  installAuthGuard(router);
  router.afterEach((to) => {
    document.title = to.meta.title ? `${to.meta.title} · ${APP_NAME}` : APP_NAME;
  });
  return router;
}
