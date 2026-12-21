import { createApp } from "vue";
import { createPinia } from "pinia";
import { VueQueryPlugin } from "@tanstack/vue-query";
import { queryClient } from "./lib/queryClient";
import "./style.css";
import App from "./App.vue";
import { createAppRouter } from "./router";

// The plugin mounts the client: that is what refreshes a page when you come back to the tab (#166).
createApp(App).use(createPinia()).use(VueQueryPlugin, { queryClient }).use(createAppRouter()).mount("#app");
