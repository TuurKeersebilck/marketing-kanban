/** Backend TicketKey.Format: SOC-007, SOC-1000. */
export const ticketKey = (prefix: string, number: number) => `${prefix}-${String(number).padStart(3, "0")}`;

/**
 * The full address of a ticket (#93): the board route with the ticket open, `/b/SOC/SOC-007`, the
 * same link emails use (the router has no base path). It opens the panel for any ticket, also one in
 * the backlog or archived. Built from the board's prefix and the number, like the key, so a prefix
 * changed while the ticket is open can't give a link that mixes the two.
 */
export function ticketUrl(prefix: string, number: number, origin = window.location.origin): string {
  return new URL(`/b/${encodeURIComponent(prefix)}/${encodeURIComponent(ticketKey(prefix, number))}`, origin).href;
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
  const focused = document.activeElement as HTMLElement | null;
  // Inside an open dialog (the ticket panel), not on the body: a modal's focus trap would pull focus
  // back from a field outside it before the copy runs.
  const host = focused?.closest<HTMLElement>("[role=dialog]") ?? document.body;
  const area = document.createElement("textarea");
  area.value = text;
  area.setAttribute("readonly", "");
  area.style.position = "fixed";
  area.style.top = "0";
  area.style.opacity = "0";
  host.appendChild(area);
  try {
    area.focus();
    area.select();
    area.setSelectionRange(0, text.length); // iOS Safari ignores select() on a readonly field
    return document.execCommand?.("copy") ?? false;
  } catch {
    return false;
  } finally {
    area.remove();
    focused?.focus?.();
  }
}
