import roles from "./roles.json";

const WHO = [
  ["workspaceAdmin", "Workspace Admin"],
  ["boardAdmin", "Board Admin"],
  ["boardMember", "Board Member"],
] as const;

/** The role table as sentences, for the Ask box (#125): "Create boards: Workspace Admin." */
export function roleSentences(): string[] {
  return roles.rows.map((row) => {
    const who = WHO.filter(([key]) => row[key]).map(([, label]) => label);
    const list = who.length > 1 ? `${who.slice(0, -1).join(", ")} and ${who[who.length - 1]}` : (who[0] ?? "nobody");
    // Not "board": that word would make every row an answer to a question about boards.
    const archived = row.archivedBoard === false ? " (read-only once archived)" : "";
    return `${row.label}: ${list}${archived}.`;
  });
}
