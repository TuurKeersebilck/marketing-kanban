/**
 * The Help page's Ask box (#125): plain word matching over the help pages' own text, in the browser.
 * No AI and no server. Each paragraph or list item of a page is one possible answer; a question is
 * matched on its words, their other forms (archiving, archived) and a short list of synonyms.
 */

export interface HelpPassage {
  topic: string;
  topicTitle: string;
  /** The h3 above the passage, or null for the page's opening paragraphs. */
  heading: string | null;
  /** The heading's id on the page (`/help/<topic>#<anchor>`), or null for the top of the page. */
  anchor: string | null;
  text: string;
  /** Answers from one section are shown once; each row of an expanded component is its own. */
  section: string;
}

export interface HelpAnswer {
  passage: HelpPassage;
  score: number;
  /** The passage text in pieces, the words that matched the question marked. */
  parts: { text: string; hit: boolean }[];
}

/** The id a help heading gets on its page, from its text. */
export function headingAnchor(text: string): string {
  return text
    .toLowerCase()
    .normalize("NFKD")
    .replace(/[^a-z0-9]+/g, "-")
    .replace(/^-|-$/g, "");
}

/**
 * Splits a topic page's source into passages: every paragraph and list item, under its heading.
 * `expand` gives the text of components the source only names (the role table: `rolestable`, as the
 * HTML parser lowercases tag names), one passage per string.
 */
export function passagesOf(
  topic: string,
  topicTitle: string,
  source: string,
  expand: Record<string, () => string[]> = {},
): HelpPassage[] {
  const start = source.indexOf("<template>");
  const end = source.lastIndexOf("</template>");
  if (start < 0 || end < 0) return [];
  const doc = new DOMParser().parseFromString(source.slice(start + "<template>".length, end), "text/html");
  const passages: HelpPassage[] = [];
  let heading: string | null = null;
  const add = (text: string, row?: number) => {
    const anchor = heading && headingAnchor(heading);
    passages.push({ topic, topicTitle, heading, anchor, text, section: `${topic}#${anchor ?? ""}${row === undefined ? "" : `#${row}`}` });
  };
  for (const el of doc.body.querySelectorAll(["h3", "p", "li", ...Object.keys(expand)].join(", "))) {
    const component = expand[el.tagName.toLowerCase()];
    if (component) {
      component().forEach((text, row) => add(text, row));
      continue;
    }
    // A list item without its nested list: the nested items are passages of their own.
    const own = el.cloneNode(true) as Element;
    own.querySelectorAll("ul, ol").forEach((list) => list.remove());
    const text = (own.textContent ?? "").replace(/\s+/g, " ").trim();
    if (!text) continue;
    if (el.tagName === "H3") heading = text;
    else add(text);
  }
  return passages;
}

// Words that say nothing about the subject of a question.
const STOP = new Set(
  ("a about after all also am an and any are as at be been before but by can could did do does doing for from " +
    "get gets go goes going had has have help how i if in into is it its just let me more most my no not of on once only " +
    "or other our out please possible same should so some still such than that the their them then there these they this " +
    "those through to too under up use used using very want was way we were what when where which while why will with every " +
    "would you your").split(" "),
);

/**
 * dragg(ing) → drag, stopp(ed) → stop: only letters English doubles before -ing/-ed (b d g m n p r t).
 * Others belong to the word itself and stay (fill, pass, staff, buzz), and so do short words (add).
 */
const undouble = (w: string) => (w.length > 3 && /([bdgmnprt])\1$/.test(w) ? w.slice(0, -1) : w);

/** A crude English stemmer: enough to make archive, archived, archiving and archives one word. */
export function stem(word: string): string {
  let w = word.toLowerCase().replace(/'s?$/, "");
  if (w.length > 4 && w.endsWith("ies")) w = w.slice(0, -3) + "y";
  else if (w.length > 5 && w.endsWith("ing")) w = undouble(w.slice(0, -3));
  else if (w.length > 4 && w.endsWith("ed")) w = undouble(w.slice(0, -2));
  else if (w.length > 4 && /(ss|sh|ch|x)es$/.test(w)) w = w.slice(0, -2);
  else if (w.length > 3 && w.endsWith("s") && !w.endsWith("ss")) w = w.slice(0, -1);
  if (w.length > 4 && w.endsWith("e")) w = w.slice(0, -1);
  return w;
}

const words = (text: string) => text.toLowerCase().match(/[a-z0-9]+(?:'[a-z]+)?/g) ?? [];

/** Words people use for the same thing as the help pages. Each group counts as one meaning. */
const SYNONYMS = [
  "ticket card task item issue",
  "status column stage progress",
  "move drag drop",
  "delete remove erase trash",
  "assign assignee owner responsible",
  "notify notification email mail alert bell inbox",
  "label tag",
  "due deadline overdue",
  "board project",
  "invite user member people person someone colleague teammate",
  "role permission right access allowed admin who",
  "recurring repeat repeating schedule weekly monthly daily",
  "comment reply mention",
  "attachment file upload image picture photo",
  "password login sign account google",
  "avatar profile initials picture photo",
  "search find look",
  "watch watcher follow subscribe",
  "swimlane lane group",
  "priority urgent important",
  "archive hide",
  "description text format formatting",
  "phone mobile touch",
].map((g) => g.split(" ").map(stem));

function meanings(term: string): Set<string> {
  const out = new Set([term]);
  for (const group of SYNONYMS) if (group.includes(term)) group.forEach((w) => out.add(w));
  return out;
}

/** How well one word of a passage matches a question word: same word, synonym, or a shared start. */
function matchWeight(word: string, term: string, synonyms: Set<string>): number {
  if (word === term) return 1;
  if (synonyms.has(word)) return 0.8;
  const [short, long] = word.length < term.length ? [word, term] : [term, word];
  // At least five letters, so "use" or "time" doesn't match "user" or "timeline".
  return short.length >= 5 && long.startsWith(short) ? 0.6 : 0;
}

interface Indexed {
  passage: HelpPassage;
  body: string[];
  heading: string[];
}

export function createHelpSearch(passages: HelpPassage[]) {
  const indexed: Indexed[] = passages.map((passage) => ({
    passage,
    body: [...new Set(words(passage.text).map(stem))],
    heading: [...new Set(words(`${passage.heading ?? ""} ${passage.topicTitle}`).map(stem))],
  }));
  const df = new Map<string, number>();
  for (const p of indexed) for (const w of new Set([...p.body, ...p.heading])) df.set(w, (df.get(w) ?? 0) + 1);
  // How telling a word is: rarer is better. A word counts as common as its most common synonym, so
  // "card" weighs as little as "ticket".
  const idf = (synonyms: Set<string>) => {
    let count = 0;
    for (const w of synonyms) count = Math.max(count, df.get(w) ?? 0);
    return Math.log(1 + indexed.length / (1 + count));
  };

  /** The best answers to a question, best first: at most one per section of a page. */
  function ask(question: string, limit = 3): HelpAnswer[] {
    const terms = [...new Set(words(question).filter((w) => !STOP.has(w)).map(stem))].filter((t) => t.length > 1);
    if (!terms.length) return [];
    const queries = terms.map((term) => ({ term, synonyms: meanings(term), weight: 0 }));
    for (const q of queries) q.weight = idf(q.synonyms);

    const scored = indexed
      .map((p) => {
        let score = 0;
        let matched = 0;
        for (const q of queries) {
          const best = (list: string[]) => Math.max(0, ...list.map((w) => matchWeight(w, q.term, q.synonyms)));
          const inBody = best(p.body);
          const inHeading = best(p.heading);
          if (inBody || inHeading) matched++;
          score += q.weight * (inBody + 0.3 * inHeading);
        }
        // Answers that cover more of the question come first.
        return { p, score: score * (matched / queries.length) ** 2 };
      })
      .filter((s) => s.score > 0)
      // Equal scores: the shorter passage is the more direct answer.
      .sort((a, b) => b.score - a.score || a.p.passage.text.length - b.p.passage.text.length);

    // Leave out answers far weaker than the best one: they are mostly a single shared word.
    const floor = (scored[0]?.score ?? 0) * 0.35;
    const seen = new Set<string>();
    const answers: HelpAnswer[] = [];
    for (const { p, score } of scored) {
      if (score < floor) break;
      if (seen.has(p.passage.section)) continue;
      seen.add(p.passage.section);
      answers.push({ passage: p.passage, score, parts: mark(p.passage.text, queries) });
      if (answers.length === limit) break;
    }
    return answers;
  }

  return { ask, size: indexed.length };
}

function mark(text: string, queries: { term: string; synonyms: Set<string> }[]): HelpAnswer["parts"] {
  const parts: HelpAnswer["parts"] = [];
  for (const piece of text.split(/([A-Za-z0-9]+(?:'[A-Za-z]+)?)/)) {
    if (!piece) continue;
    const hit = /^[A-Za-z0-9]/.test(piece) && queries.some((q) => matchWeight(stem(piece), q.term, q.synonyms) > 0);
    const last = parts[parts.length - 1];
    if (last && last.hit === hit && !hit) last.text += piece;
    else parts.push({ text: piece, hit });
  }
  return parts;
}
