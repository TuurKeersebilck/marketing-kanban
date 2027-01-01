import { computed, ref, watch, type Ref } from "vue";

/** As many tickets as one request changes (the server refuses more). */
export const MAX_SELECTED = 100;

/**
 * Ticked tickets (#257). `ids`: what can be ticked now, in the order on the page. One that leaves it (hidden by a filter,
 * archived by someone else, another tab) is no longer ticked, also not when it comes back: nobody changes a ticket they
 * don't see.
 */
export function useSelection(ids: Ref<string[]>) {
  const picked = ref(new Set<string>());
  /** Where a range with Shift starts: the last one ticked or unticked by itself. */
  const last = ref<string | null>(null);
  const selected = computed(() => new Set(ids.value.filter((id) => picked.value.has(id))));

  watch(ids, () => {
    if (selected.value.size !== picked.value.size) picked.value = new Set(selected.value);
  });

  /** False when not all of them fit in. */
  function set(which: string[], on: boolean): boolean {
    const next = new Set(selected.value);
    for (const id of which) {
      if (!on) next.delete(id);
      else if (next.size < MAX_SELECTED) next.add(id);
    }
    picked.value = next;
    return !on || which.every((id) => next.has(id));
  }

  /** `range`: everything from the last one up to this one, all to what this one becomes. */
  function toggle(id: string, range = false): boolean {
    const on = !selected.value.has(id);
    const from = range && last.value ? ids.value.indexOf(last.value) : -1;
    const to = ids.value.indexOf(id);
    last.value = id;
    if (from < 0 || to < 0) return set([id], on);
    const between = ids.value.slice(Math.min(from, to), Math.max(from, to) + 1);
    return set(from > to ? between.reverse() : between, on); // what doesn't fit is the far end
  }

  /** All of them, or none when they all are already (or when no more fit in, so a second press takes them off). */
  function toggleAll(which: string[]): boolean {
    const on = which.filter((id) => selected.value.has(id));
    const off = on.length === which.length || (on.length > 0 && selected.value.size >= MAX_SELECTED);
    last.value = null;
    return set(which, !off);
  }

  function clear() {
    picked.value = new Set();
  }

  return { selected, last, toggle, toggleAll, clear };
}

/** For the box of a whole column. */
export function checkedState(which: string[], selected: ReadonlySet<string>): boolean | "indeterminate" {
  const on = which.filter((id) => selected.has(id)).length;
  return on === 0 ? false : on === which.length ? true : "indeterminate";
}
