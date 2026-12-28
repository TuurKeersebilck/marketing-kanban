import { api } from "./api";

/** The privacy notice and the terms of use (#239), as in the address of their page. */
export type LegalKind = "privacy" | "terms";

export interface LegalText {
  kind: "Privacy" | "Terms";
  /** Sanitized HTML. */
  body: string;
  changedAt: string;
}

/** Mirrors LegalText.MaxLength on the server. */
export const LEGAL_MAX_LENGTH = 100_000;

export const LEGAL_TITLES: Record<LegalKind, string> = { privacy: "Privacy notice", terms: "Terms of use" };

export const legalService = {
  /** Public. 404 when there is none. */
  async get(kind: LegalKind): Promise<LegalText> {
    return (await api.get<LegalText>(`/legal/${kind}`)).data;
  },
  /** The ones that exist, for Settings. */
  async all(): Promise<LegalText[]> {
    return (await api.get<LegalText[]>("/settings/legal")).data;
  },
  /**
   * Public at once; null takes the page away. Returns the ones that exist now. `changedAt` is that of the text this one
   * started from (null: there was none): 409 LEGAL_TEXT_CHANGED when someone else saved another one meanwhile.
   */
  async save(kind: LegalKind, body: string | null, changedAt: string | null): Promise<LegalText[]> {
    return (await api.put<LegalText[]>(`/settings/legal/${kind}`, { body, changedAt })).data;
  },
};
