import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { importedByCss, licencesOf } from "../../../licences";

/** #241: what the build writes in licences.txt, and what makes it fail. */
describe("licencesOf", () => {
  let root = "";
  const file = (path: string, text = "") => {
    mkdirSync(dirname(join(root, path)), { recursive: true });
    writeFileSync(join(root, path), text);
  };
  const add = (folder: string, json: object, files: Record<string, string> = { LICENSE: "Do as you like." }) => {
    file(`node_modules/${folder}/package.json`, JSON.stringify({ name: folder.split("node_modules/").pop(), version: "1.0.0", license: "MIT", ...json }));
    for (const [name, text] of Object.entries(files)) file(`node_modules/${folder}/${name}`, text);
  };
  beforeEach(() => {
    root = mkdtempSync(join(tmpdir(), "licences-"));
  });
  afterEach(() => rmSync(root, { recursive: true }));

  it("lists each package of the files once, with its notice, and says the same text once", () => {
    add("one", {});
    add("@scope/two", { version: "2.0.0" });
    add("three", { license: "Apache-2.0" }, { "license.md": "\r\nApache text\r\n", NOTICE: "Contains a thing.", "license-check.txt.d/x": "", "README.md": "no" });
    add("unused", {});

    const text = licencesOf(["node_modules/one/a.js", join(root, "node_modules/one/b.js"), "node_modules/@scope/two/dist/x.js", "node_modules/three/i.js", "src/main.ts"], root);

    const line = "=".repeat(80);
    expect(text).toBe(
      "This app contains the work of others, below with the licence of each.\n\n" +
        `${line}\n@scope/two 2.0.0 (MIT)\none 1.0.0 (MIT)\n${line}\n\nDo as you like.\n\n` +
        `${line}\nthree 1.0.0 (Apache-2.0)\n${line}\n\nApache text\n\nContains a thing.\n`,
    );
  });

  it("finds the package a file is from when a package has packages of its own", () => {
    add("outer", {}, { LICENSE: "outer text" });
    add("outer/node_modules/inner", { version: "3.0.0" }, { LICENSE: "inner text" });
    const text = licencesOf(["node_modules/outer/node_modules/inner/x.js"], root);
    expect(text).toContain("inner 3.0.0 (MIT)");
    expect(text).not.toContain("outer");
  });

  it("adds the licence of a part, when the build ships it", () => {
    add("viewer", {}, { LICENSE: "viewer text", "fonts/LICENSE_FONT": "font text", "other/LICENSE": "not shipped" });
    const text = licencesOf(["node_modules/viewer/x.js", "node_modules/viewer/fonts/LICENSE_FONT"], root);
    expect(text).toContain("viewer 1.0.0, fonts/LICENSE_FONT\n");
    expect(text).toContain("font text");
    expect(text).not.toContain("not shipped");
  });

  it.each(["under the GNU General Public\n  License v.2 with exceptions", "GNU Lesser General Public License", "the GNU Affero General Public License v3", "SPDX: GPL-2.0-only", "LGPLv3"])("fails when a part names the GPL, whatever its package says: %j", (text) => {
    add("viewer", {}, { LICENSE: "viewer text", "fonts/LICENSE_FONT": text });
    expect(() => licencesOf(["node_modules/viewer/x.js"], root)).not.toThrow();
    expect(() => licencesOf(["node_modules/viewer/fonts/LICENSE_FONT"], root)).toThrow("- viewer 1.0.0, fonts/LICENSE_FONT: its text names the GPL, which isn't one we accept");
  });

  it("doesn't take code for a licence", () => {
    add("tool", {}, { "LICENSE-MIT": "MIT text", "license.js": "code()", "dist/license.js": "more()" });
    const text = licencesOf(["node_modules/tool/dist/license.js"], root);
    expect(text).toContain("MIT text");
    expect(text).not.toMatch(/code\(\)|more\(\)|dist/);
    add("only-code", {}, { "license-check.js": "code()" });
    expect(() => licencesOf(["node_modules/only-code/x.js"], root)).toThrow("only-code 1.0.0: it comes without the text of its licence (MIT)");
  });

  it("has the text for a package without one only as long as its licence stays the same", () => {
    add("@microsoft/signalr", {}, {});
    expect(licencesOf(["node_modules/@microsoft/signalr/x.js"], root)).toContain("Copyright (c) .NET Foundation and Contributors");
    add("@microsoft/signalr", { license: "Apache-2.0" }, {});
    expect(() => licencesOf(["node_modules/@microsoft/signalr/x.js"], root)).toThrow("without the text of its licence (Apache-2.0)");
  });

  it("names shadcn-vue when components copied from it are in the app", () => {
    expect(licencesOf(["src/components/ui/button/Button.vue"], root)).toContain("shadcn-vue, copied into this app (MIT)\n");
    expect(licencesOf(["src/components/Other.vue"], root)).not.toContain("shadcn-vue");
  });

  it("finds the packages of our stylesheets, also of one that another one takes in", () => {
    file("src/style.css", `@import "tailwindcss";\n@import './theme.css';\n@import url("https://example.test/x.css");`);
    file("src/theme.css", `@import "@scope/animations/all.css";\n@import "./style.css";\n@plugin "forms";`);
    file("src/Page.vue", `<style scoped>\n@import "extra";\n</style>`);
    file("node_modules/theirs/x.css", `@import "of-theirs";`);
    const found = (id: string) => importedByCss(join(root, id)).map((f) => f.split("node_modules/")[1]).sort();
    expect(found("src/style.css")).toEqual(["@scope/animations", "forms", "tailwindcss"]);
    expect(found("src/Page.vue?vue&type=style&index=0&lang.css")).toEqual(["extra"]);
    expect(found("node_modules/theirs/x.css")).toEqual([]);
    expect(found("src/gone.css")).toEqual([]);
  });

  it("fails with every package that has no licence, no text, or a licence we don't accept", () => {
    add("fine", {});
    add("none", { license: undefined });
    add("textless", {}, {});
    add("copyleft", { license: "AGPL-3.0-only" });
    add("old-style", { license: { type: "MIT" } });
    const files = ["fine", "none", "textless", "copyleft", "old-style"].map((p) => `node_modules/${p}/x.js`);
    expect(() => licencesOf(files, root)).toThrow(
      "These packages end up in the app (frontend/licences.ts):\n" +
        `- copyleft 1.0.0: its licence ("AGPL-3.0-only") isn't one we accept\n` +
        "- none 1.0.0: it doesn't say which licence it has\n" +
        `- old-style 1.0.0: its licence ({"type":"MIT"}) isn't one we accept\n` +
        "- textless 1.0.0: it comes without the text of its licence (MIT)",
    );
  });
});
