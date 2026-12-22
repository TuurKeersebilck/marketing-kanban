import { createVAutoAnimate } from "@formkit/auto-animate/vue";

/**
 * `v-auto-animate` (#174): a list's direct children slide and fade when they are added, removed or move,
 * instead of jumping (AutoAnimate). One duration for the whole app, close to the 180 ms page fade-in (#168).
 * AutoAnimate turns itself off for `prefers-reduced-motion`, and without `ResizeObserver` (tests). Items that
 * are already there when the list mounts don't animate: only later changes do. Import it where it is used;
 * `<script setup>` picks it up by its `v` name.
 */
export const vAutoAnimate = createVAutoAnimate({ duration: 200, easing: "ease-out" });
