import { toast } from "vue-sonner";

/** All toasts go through here, so wording and durations stay consistent. */
export function useAppToast() {
  return {
    success: (message: string, description?: string) => toast.success(message, { description }),
    /** A success toast with an Undo button, kept up long enough to notice a mis-click. */
    successWithUndo: (message: string, onUndo: () => void) =>
      toast.success(message, { duration: 15_000, action: { label: "Undo", onClick: onUndo } }),
    error: (message: string, description?: string) => toast.error(message, { description, duration: 6000 }),
    info: (message: string, description?: string) => toast.info(message, { description }),
    /** Info to act on, such as an address to copy by hand: stays until closed. */
    infoLong: (message: string, description?: string) => toast.info(message, { description, duration: Infinity, closeButton: true }),
  };
}
