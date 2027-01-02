import { computed, nextTick, ref, watch, type Ref } from "vue";

/** How far outside the scroll box the end of the drawn part may be before more is added: about a screen ahead. */
const AHEAD = "800px";

function scrollBox(el: HTMLElement): HTMLElement | null {
  for (let box = el.parentElement; box; box = box.parentElement)
    if (/auto|scroll/.test(getComputedStyle(box).overflowY)) return box;
  return null;
}

/**
 * A long list, drawn from its start: `first` items, and `step` more each time `end` comes near the visible part of
 * its scroll box (#269: a board with 3,300 cards froze the browser for 14 seconds). `end` is the element right after
 * the list, there while `hidden` is above 0; it is a "Show more" button, for who gets there without scrolling.
 *
 * `shown` can be written, for dragging: it is always the start of the whole list, so the positions in it are the
 * same, and what isn't drawn stays behind it.
 */
export function useGrowingList<T>(
  all: Ref<T[]>,
  end: () => HTMLElement | null,
  { first, step }: { first: number; step: number },
) {
  const limit = ref(first);
  const shown = computed<T[]>({
    get: () => all.value.slice(0, limit.value),
    set: (next) => {
      const rest = all.value.slice(limit.value);
      // Dropped here from another list: a card at the end must not fall off the drawn part.
      limit.value = Math.max(limit.value, next.length);
      all.value = [...next, ...rest];
    },
  });
  const hidden = computed(() => Math.max(0, all.value.length - limit.value));
  const more = () => {
    limit.value += step;
  };

  watch(end, (el, _, onCleanup) => {
    if (!el) return;
    const observer = new IntersectionObserver(
      async (entries) => {
        if (!entries.at(-1)?.isIntersecting) return;
        more();
        await nextTick();
        // It only tells when this changes: ask again, for when the end is still near after adding these.
        observer.unobserve(el);
        if (end() === el) observer.observe(el);
      },
      { root: scrollBox(el), rootMargin: AHEAD },
    );
    observer.observe(el);
    onCleanup(() => observer.disconnect());
  });

  return { shown, hidden, more, reset: () => (limit.value = first) };
}
