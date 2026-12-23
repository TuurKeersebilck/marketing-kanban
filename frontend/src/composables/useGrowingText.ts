import { nextTick, watch, type Ref } from "vue";
import { useResizeObserver } from "@vueuse/core";

/** A textarea as high as its text, so one long line wraps instead of scrolling sideways. */
export function useGrowingText(field: Ref<HTMLTextAreaElement | null>, text: () => string) {
  function fit() {
    const el = field.value;
    if (!el) return;
    el.style.height = "auto";
    if (el.scrollHeight) el.style.height = `${el.scrollHeight}px`;
  }
  watch([text, field], () => void nextTick(fit));
  useResizeObserver(field, fit);
}

/** Still one line of text: pasted line breaks become spaces. */
export const oneLine = (text: string) => text.replace(/\s*[\r\n]+\s*/g, " ");
