/**
 * The full address of a ticket (#93): the board route with the ticket open, `/b/SOC/SOC-007`, the
 * same link emails use. It opens the panel for any ticket, also one in the backlog or archived.
 */
export function ticketUrl(prefix: string, key: string, origin = window.location.origin, base = import.meta.env.BASE_URL): string {
  return new URL(`b/${encodeURIComponent(prefix)}/${encodeURIComponent(key)}`, new URL(base, origin)).href;
}

/**
 * Copies text to the clipboard. The Clipboard API needs a secure context (HTTPS or localhost) and
 * can be refused; the older selection copy covers plain HTTP. False when both fail, so the caller can
 * show the text to copy by hand.
 */
export async function copyText(text: string): Promise<boolean> {
  try {
    if (navigator.clipboard?.writeText) {
      await navigator.clipboard.writeText(text);
      return true;
    }
  } catch {
    // Refused (no permission, document not focused): try the fallback.
  }
  const area = document.createElement("textarea");
  area.value = text;
  area.setAttribute("readonly", "");
  area.style.position = "fixed";
  area.style.opacity = "0";
  document.body.appendChild(area);
  const focused = document.activeElement as HTMLElement | null;
  try {
    area.select();
    return document.execCommand?.("copy") ?? false;
  } catch {
    return false;
  } finally {
    area.remove();
    focused?.focus?.();
  }
}
