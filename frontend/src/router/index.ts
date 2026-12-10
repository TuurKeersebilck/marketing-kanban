import { createRouter, createWebHistory, type RouteRecordRaw } from "vue-router";
import AppLayout from "@/components/layout/AppLayout.vue";

declare module "vue-router" {
  interface RouteMeta {
    /** Shown in the page header and the browser tab. */
    title?: string;
  }
}

export const routes: RouteRecordRaw[] = [
  {
    path: "/",
    component: AppLayout,
    children: [
      { path: "", name: "home", component: () => import("@/views/HomeView.vue"), meta: { title: "Home" } },
      { path: "settings", name: "settings", component: () => import("@/views/SettingsView.vue"), meta: { title: "Settings" } },
      { path: ":pathMatch(.*)*", name: "not-found", component: () => import("@/views/NotFoundView.vue"), meta: { title: "Not found" } },
    ],
  },
];

export const APP_NAME = "Marketing Kanban";

export function createAppRouter() {
  const router = createRouter({ history: createWebHistory(), routes });
  router.afterEach((to) => {
    document.title = to.meta.title ? `${to.meta.title} · ${APP_NAME}` : APP_NAME;
  });
  return router;
}
