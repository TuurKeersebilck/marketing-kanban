import { existsSync, readdirSync, readFileSync } from "node:fs";
import { basename, dirname, resolve } from "node:path";
import type { Plugin } from "vite";

/** Served next to the app; Help links to it. */
export const LICENCES_FILE = "licences.txt";

/**
 * The licences we accept for what ends up in the app (#241). All of them allow that, and ask that their text comes along.
 * Another one fails the build: read what it asks for before adding it.
 */
const ACCEPTED = ["Apache-2.0", "ISC", "MIT", "OFL-1.1"];

const mit = (title: string, copyright: string) => `${title}

${copyright}

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.`;

/** Packages that don't come with their licence text: the one in their repository. A new one fails the build until it is here. */
const WITHOUT_FILE: Record<string, { license: string; text: string }> = {
  "@microsoft/signalr": { license: "MIT", text: mit("The MIT License (MIT)", "Copyright (c) .NET Foundation and Contributors\n\nAll rights reserved.") },
};

/** Code of others that is no package: it was copied into our source, by the shadcn-vue command that adds a component. */
const COPIED = [{ folder: "/src/components/ui/", heading: "shadcn-vue, copied into this app (MIT)", text: mit("MIT License", "Copyright (c) 2023 unovue") }];

// The same names as in the backend's LicenceList. Not every extension: a license.js is code.
const LICENCE = /^(licen[cs]e|copying)([-_][\w-]+)?(\.(md|txt))?$/i;
const NOTICE = /^(notice|third[-_]?party[-_]?notices?)(\.(md|txt))?$/i;
// Its Lesser and Affero kinds too, in full or by their short name.
const GPL = /GNU\s+(\w+\s+)?General\s+Public\s+License|\b[AL]?GPL/i;
const LINE = "=".repeat(80);

const read = (file: string) => readFileSync(file, "utf8").replaceAll("\r\n", "\n").replace(/^\n+/, "").trimEnd();

/**
 * Name, version and licence text of every package these files come from, the same text once. A licence file that is shipped
 * itself, like the ones next to pdf.js's fonts, is about a part of its package that has another licence.
 * Throws with everything that is wrong at once.
 */
export function licencesOf(shipped: string[], root: string): string {
  const packages = new Map<string, Set<string>>();
  const byText = new Map<string, Set<string>>();
  const add = (text: string, heading: string) => byText.set(text, (byText.get(text) ?? new Set()).add(heading));
  for (const file of shipped) {
    const path = resolve(root, file).replaceAll("\\", "/");
    const folder = /^.*\/node_modules\/(?:@[^/]+\/)?[^/]+/.exec(path)?.[0]; // the last one: a package can have packages of its own
    if (!folder) {
      for (const copied of COPIED) if (path.includes(copied.folder)) add(copied.text, copied.heading);
      continue;
    }
    const parts = packages.get(folder) ?? packages.set(folder, new Set()).get(folder)!;
    if (LICENCE.test(basename(path))) parts.add(path);
  }

  const problems: string[] = [];
  for (const [folder, parts] of packages) {
    const { name, version, license } = JSON.parse(readFileSync(`${folder}/package.json`, "utf8")) as { name: string; version: string; license?: unknown };
    const title = `${name} ${version}`;
    if (typeof license !== "string" || !ACCEPTED.includes(license)) {
      problems.push(`${title}: ${license ? `its licence (${JSON.stringify(license)}) isn't one we accept` : "it doesn't say which licence it has"}`);
      continue;
    }
    const files = readdirSync(folder, { withFileTypes: true }).filter((f) => f.isFile()).map((f) => f.name).sort();
    const own = files.filter((f) => LICENCE.test(f)).map((f) => read(`${folder}/${f}`));
    if (own.length === 0 && WITHOUT_FILE[name]?.license === license) own.push(WITHOUT_FILE[name].text);
    if (own.length === 0) {
      problems.push(`${title}: it comes without the text of its licence (${license})`);
      continue;
    }
    add([...own, ...files.filter((f) => NOTICE.test(f)).map((f) => read(`${folder}/${f}`))].join("\n\n"), `${title} (${license})`);
    for (const part of parts) {
      if (part === `${folder}/${basename(part)}`) continue;
      const [text, heading] = [read(part), `${title}, ${part.slice(folder.length + 1)}`];
      // Only the text says which licence a part has. The one to stop on: it asks for more than its text to come along (#245).
      if (GPL.test(text)) problems.push(`${heading}: its text names the GPL, which isn't one we accept`);
      else add(text, heading);
    }
  }
  if (problems.length > 0) throw new Error(`These packages end up in the app (frontend/licences.ts):\n- ${problems.sort().join("\n- ")}`);

  const compare = (a: string, b: string) => a.localeCompare(b, "en");
  const sections = [...byText].map(([text, headings]) => ({ text, heading: [...headings].sort(compare).join("\n") }));
  return [
    "This app contains the work of others, below with the licence of each.",
    ...sections.sort((a, b) => compare(a.heading, b.heading)).map(({ heading, text }) => `${LINE}\n${heading}\n${LINE}\n\n${text}`),
  ].join("\n\n") + "\n";
}

/**
 * The packages a stylesheet of ours takes in, itself or through another one of ours: Tailwind puts them in the CSS, so they are
 * no modules of the build.
 */
export function importedByCss(id: string, seen = new Set<string>()): string[] {
  const file = id.split("?")[0]!.replaceAll("\\", "/");
  if (seen.has(file) || file.includes("/node_modules/") || !/\.(css|vue)$/.test(file) || !existsSync(file)) return [];
  seen.add(file);
  return [...readFileSync(file, "utf8").matchAll(/@(?:import|plugin)\s+["']([^"']+)["']/g)].flatMap(([, name]) =>
    name!.startsWith(".") ? importedByCss(resolve(dirname(file), name!), seen) : (/^(?:@[^/]+\/)?[^@/:]+(?=\/|$)/.exec(name!) ?? []).map((n) => `node_modules/${n}`),
  );
}

/**
 * Makes licences.txt during the build, of what is really in it: code that is left out as unused doesn't count, and neither do
 * tools. Vite's own `build.license` only looks at scripts (no fonts, no CSS) and lets a package without a licence pass.
 */
export function licences(): Plugin {
  let root = "";
  return {
    name: "licences",
    enforce: "post", // after the plugins that add files
    configResolved(config) {
      root = config.root;
    },
    generateBundle(_, bundle) {
      const files = Object.values(bundle).flatMap((f) => (f.type === "chunk" ? f.moduleIds : f.originalFileNames)).filter((f) => !f.startsWith("\0"));
      this.emitFile({ type: "asset", fileName: LICENCES_FILE, source: licencesOf([...files, ...files.flatMap((f) => importedByCss(f))], root) });
    },
    configureServer(server) {
      server.middlewares.use(`/${LICENCES_FILE}`, (_, res) => {
        res.setHeader("Content-Type", "text/plain; charset=utf-8");
        res.end("The build makes this list: npm run build, then dist/licences.txt\n");
      });
    },
  };
}
