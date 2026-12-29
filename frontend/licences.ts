import { existsSync, readdirSync, readFileSync } from "node:fs";
import { basename, resolve } from "node:path";
import type { Plugin } from "vite";

/** Served next to the app; Help links to it. */
export const LICENCES_FILE = "licences.txt";

/**
 * The licences we accept for what ends up in the app (#241). All of them allow that, and ask that their text comes along.
 * Another one fails the build: read what it asks for before adding it.
 */
const ACCEPTED = ["Apache-2.0", "ISC", "MIT", "OFL-1.1"];

/** Packages that don't come with their licence text: the one in their repository. A new one fails the build until it is here. */
const WITHOUT_FILE: Record<string, string> = {
  "@microsoft/signalr": `The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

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
SOFTWARE.`,
};

const LICENCE = /^(licen[cs]e|copying)([-_.].*)?$/i;
const NOTICE = /^(notice|third[-_]?party[-_]?notices?)(\.\w+)?$/i;
const LINE = "=".repeat(80);

const read = (file: string) => readFileSync(file, "utf8").replaceAll("\r\n", "\n").replace(/^\n+/, "").trimEnd();

/**
 * Name, version and licence text of every package these files come from, the same text once. A licence file that is shipped
 * itself, like the ones next to pdf.js's fonts, is about a part of its package that has another licence.
 * Throws with everything that is wrong at once.
 */
export function licencesOf(shipped: string[], root: string): string {
  const packages = new Map<string, Set<string>>();
  for (const file of shipped) {
    const path = resolve(root, file).replaceAll("\\", "/");
    const folder = /^.*\/node_modules\/(?:@[^/]+\/)?[^/]+/.exec(path)?.[0]; // the last one: a package can have packages of its own
    if (!folder) continue;
    const parts = packages.get(folder) ?? packages.set(folder, new Set()).get(folder)!;
    if (LICENCE.test(basename(path))) parts.add(path);
  }

  const problems: string[] = [];
  const byText = new Map<string, Set<string>>();
  for (const [folder, parts] of packages) {
    const { name, version, license } = JSON.parse(readFileSync(`${folder}/package.json`, "utf8")) as { name: string; version: string; license?: unknown };
    const title = `${name} ${version}`;
    if (typeof license !== "string" || !ACCEPTED.includes(license)) {
      problems.push(`${title}: ${license ? `its licence (${JSON.stringify(license)}) isn't one we accept` : "it doesn't say which licence it has"}`);
      continue;
    }
    const files = readdirSync(folder, { withFileTypes: true }).filter((f) => f.isFile()).map((f) => f.name).sort();
    const own = files.filter((f) => LICENCE.test(f)).map((f) => read(`${folder}/${f}`));
    if (own.length === 0 && WITHOUT_FILE[name]) own.push(WITHOUT_FILE[name]);
    if (own.length === 0) {
      problems.push(`${title}: it comes without the text of its licence (${license})`);
      continue;
    }
    const add = (text: string, heading: string) => byText.set(text, (byText.get(text) ?? new Set()).add(heading));
    add([...own, ...files.filter((f) => NOTICE.test(f)).map((f) => read(`${folder}/${f}`))].join("\n\n"), `${title} (${license})`);
    for (const part of parts)
      if (part !== `${folder}/${basename(part)}`) add(read(part), `${title}, ${part.slice(folder.length + 1)}`);
  }
  if (problems.length > 0) throw new Error(`These packages end up in the app (frontend/licences.ts):\n- ${problems.sort().join("\n- ")}`);

  const compare = (a: string, b: string) => a.localeCompare(b, "en");
  const sections = [...byText].map(([text, headings]) => ({ text, heading: [...headings].sort(compare).join("\n") }));
  return [
    "This app contains the work of others, below with the licence of each.",
    ...sections.sort((a, b) => compare(a.heading, b.heading)).map(({ heading, text }) => `${LINE}\n${heading}\n${LINE}\n\n${text}`),
  ].join("\n\n") + "\n";
}

/** The packages a stylesheet of ours takes in: Tailwind puts them in the CSS itself, so they are no modules of the build. */
function importedByCss(id: string): string[] {
  const file = id.split("?")[0]!;
  if (id.includes("/node_modules/") || !/\.(css|vue)$/.test(file) || !existsSync(file)) return [];
  return [...readFileSync(file, "utf8").matchAll(/@(?:import|plugin)\s+["']((?:@[^/"']+\/)?[^@./"'][^/"']*)/g)].map((m) => `node_modules/${m[1]}`);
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
      this.emitFile({ type: "asset", fileName: LICENCES_FILE, source: licencesOf([...files, ...files.flatMap(importedByCss)], root) });
    },
    configureServer(server) {
      server.middlewares.use(`/${LICENCES_FILE}`, (_, res) => {
        res.setHeader("Content-Type", "text/plain; charset=utf-8");
        res.end("The build makes this list: npm run build, then dist/licences.txt\n");
      });
    },
  };
}
