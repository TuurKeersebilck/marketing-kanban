import { useRoute } from "vue-router";

/** Why a trip to Google ended without signing in: the codes the server puts in ?error= (#200). */
const MESSAGES = {
  GOOGLE_CANCELLED: "You didn't finish signing in at Google. Try again when you're ready.",
  GOOGLE_FAILED: "Signing in with Google didn't work. Try again; if it keeps failing, tell your workspace admin.",
  GOOGLE_LINK_RETRY: "Signing in with Google didn't work. Open the link in your email again.",
  TOO_MANY_ATTEMPTS: "Too many attempts. Try again in a few minutes.",
  GOOGLE_NO_ACCESS: "This Google account doesn't have access. Ask a workspace admin to invite you, or choose another account.",
  GOOGLE_NOT_CONNECTED: "You have an account here, but it isn't connected to this Google account yet. Use Connect your account below.",
  INVITE_LINK_NEEDED: "You're invited, but not in yet: open the link in your invitation email first.",
  GOOGLE_ACCOUNT_MISMATCH: "That Google account has another email address than this link is for.",
  GOOGLE_ACCOUNT_IN_USE: "That Google account is already connected to someone else here. Ask a workspace admin for help.",
  USER_EXISTS: "You already have an account here. Go to the sign-in page and continue with Google.",
  INVITE_INVALID: "This invitation link is invalid or has expired. Ask for a new one.",
} as const;

export type GoogleError = { code: string; message: string };

/**
 * Reads the error once, when the page opens. Only known codes: the address is anyone's to write, so its text is never
 * shown. An unknown code still says that it failed.
 */
export function useGoogleError(): GoogleError | null {
  const code = useRoute().query.error;
  if (typeof code !== "string" || !code) return null;
  return { code, message: Object.hasOwn(MESSAGES, code) ? MESSAGES[code as keyof typeof MESSAGES] : MESSAGES.GOOGLE_FAILED };
}
