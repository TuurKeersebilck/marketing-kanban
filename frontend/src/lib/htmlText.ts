/** The words of a description or template, for a one-line preview. A parsed document runs no scripts and loads nothing. */
export function htmlText(html: string): string {
  const spaced = html.replace(/<\/(?:p|h[1-6]|li|pre|blockquote|div)>|<br\s*\/?>|<hr\s*\/?>/gi, " $&");
  return (new DOMParser().parseFromString(spaced, "text/html").body.textContent ?? "").replace(/\s+/g, " ").trim();
}
