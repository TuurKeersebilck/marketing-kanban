import { api } from "./api";
import type { UserRef } from "./tickets";

/** 25 MB, like the server (and nginx): checked here first so a too-big file never starts uploading. */
export const ATTACHMENT_MAX_BYTES = 25 * 1024 * 1024;
/** The only types the server shows in the browser, and the only ones that can go in a description. */
export const INLINE_IMAGE_TYPES = ["image/png", "image/jpeg", "image/gif", "image/webp"];

export interface Attachment {
  id: string;
  ticketId: string;
  fileName: string;
  contentType: string;
  size: number;
  isInline: boolean;
  uploadedBy: UserRef;
  createdAt: string;
  /** Same-origin download address (the API path, cookie-authenticated). */
  url: string;
}

export const attachmentService = {
  async list(boardId: string, ticketId: string): Promise<Attachment[]> {
    return (await api.get<Attachment[]>(`/boards/${boardId}/tickets/${ticketId}/attachments`)).data;
  },
  /** `inline`: an image for the description, kept out of the file list. */
  async upload(boardId: string, ticketId: string, file: File, inline = false, onProgress?: (fraction: number) => void): Promise<Attachment> {
    const form = new FormData();
    form.append("file", file);
    if (inline) form.append("inline", "true");
    // The shared instance defaults to JSON, which would make axios serialize the form as JSON.
    return (await api.post<Attachment>(`/boards/${boardId}/tickets/${ticketId}/attachments`, form, {
      headers: { "Content-Type": "multipart/form-data" },
      onUploadProgress: (e) => onProgress?.(e.total ? e.loaded / e.total : 0),
    })).data;
  },
  async remove(boardId: string, attachmentId: string): Promise<void> {
    await api.delete(`/boards/${boardId}/attachments/${attachmentId}`);
  },
  /** The file's bytes for a preview (#135), through the same authorized download endpoint. */
  async content<T extends "arraybuffer" | "blob" | "text">(
    boardId: string,
    attachmentId: string,
    as: T,
    signal?: AbortSignal,
  ): Promise<T extends "text" ? string : T extends "blob" ? Blob : ArrayBuffer> {
    return (await api.get(`/boards/${boardId}/attachments/${attachmentId}`, { responseType: as, signal })).data;
  },
};

/** "2.4 MB", "830 KB", "12 bytes". */
export function formatSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} ${bytes === 1 ? "byte" : "bytes"}`;
  if (bytes < 1024 * 1024) return `${Math.round(bytes / 1024)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}
