import { toast } from "vue-sonner";

/** All toasts go through here, so wording and durations stay consistent. */
export function useAppToast() {
  return {
    /** With a second line to read, it stays up longer. */
    success: (message: string, description?: string) => toast.success(message, description ? { description, duration: 10_000 } : {}),
    /** A success toast with an Undo button, kept up long enough to notice a mis-click. */
    successWithUndo: (message: string, onUndo: () => void, description?: string) =>
      toast.success(message, { duration: 15_000, action: { label: "Undo", onClick: onUndo }, ...(description && { description }) }),
    /** Takes a message away early, by what showing it returned: its button would no longer work. */
    dismiss: (id: string | number) => toast.dismiss(id),
    /** Something new was made elsewhere on the page: a button to go there. */
    successWithOpen: (message: string, onOpen: () => void) =>
      toast.success(message, { duration: 10_000, action: { label: "Open", onClick: onOpen } }),
    error: (message: string, description?: string) => toast.error(message, { description, duration: 6000 }),
    /** A page that couldn't be loaded: stays until it is tried again or closed. */
    loadFailed: (reload: () => void) =>
      toast.error("This page couldn't be loaded", {
        id: "load-failed",
        description: "Check your connection and try again.",
        duration: Infinity,
        action: { label: "Reload", onClick: reload },
      }),
    info: (message: string, description?: string) => toast.info(message, description ? { description, duration: 10_000 } : {}),
    /** Info to act on, such as an address to copy by hand: stays until closed. */
    infoLong: (message: string, description?: string) => toast.info(message, { description, duration: Infinity, closeButton: true }),
  };
}
