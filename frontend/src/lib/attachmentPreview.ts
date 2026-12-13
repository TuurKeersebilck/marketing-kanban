import { INLINE_IMAGE_TYPES } from "@/services/attachments";

/** What an attachment can be shown as inside the app; anything else stays a download (#135). */
export type PreviewKind = "image" | "pdf" | "text" | "video" | "audio";

interface PreviewFile {
  fileName: string;
  contentType: string;
}

/**
 * The browser's type at upload, or else the extension: a CSV from Windows often arrives as
 * application/vnd.ms-excel, a .md file as application/octet-stream.
 */
const BY_TYPE: Record<string, PreviewKind> = {
  "application/pdf": "pdf",
  "text/plain": "text",
  "text/csv": "text",
  "text/markdown": "text",
  "text/tab-separated-values": "text",
  "application/json": "text",
  "video/mp4": "video",
  "video/webm": "video",
  "video/quicktime": "video",
  "audio/mpeg": "audio",
  "audio/mp4": "audio",
  "audio/x-m4a": "audio",
  "audio/wav": "audio",
  "audio/x-wav": "audio",
  "audio/ogg": "audio",
  "audio/webm": "audio",
};

/** Extension → the type a media blob is made with. Fixed here, never taken from the server or the file. */
const MEDIA_BY_EXTENSION: Record<string, { kind: "video" | "audio"; type: string }> = {
  mp4: { kind: "video", type: "video/mp4" },
  m4v: { kind: "video", type: "video/mp4" },
  mov: { kind: "video", type: "video/mp4" }, // mostly H.264 in an MP4-like box: browsers play it as MP4
  webm: { kind: "video", type: "video/webm" },
  mp3: { kind: "audio", type: "audio/mpeg" },
  m4a: { kind: "audio", type: "audio/mp4" },
  wav: { kind: "audio", type: "audio/wav" },
  ogg: { kind: "audio", type: "audio/ogg" },
  oga: { kind: "audio", type: "audio/ogg" },
};

const TEXT_EXTENSIONS = new Set(["txt", "csv", "tsv", "md", "json", "log"]);

const extension = (name: string) => {
  const dot = name.lastIndexOf(".");
  return dot < 0 ? "" : name.slice(dot + 1).toLowerCase();
};

export function previewKind(f: PreviewFile): PreviewKind | null {
  const type = f.contentType.toLowerCase().split(";")[0]!.trim();
  if (INLINE_IMAGE_TYPES.includes(type)) return "image";
  const byType = BY_TYPE[type];
  if (byType) return byType;
  const ext = extension(f.fileName);
  if (ext === "pdf") return "pdf";
  if (TEXT_EXTENSIONS.has(ext)) return "text";
  return MEDIA_BY_EXTENSION[ext]?.kind ?? null;
}

/**
 * The type a video or audio blob is played with: one from a fixed list, so a file can never become
 * something a browser would run as a page. Unknown extension: the plain type of its kind.
 */
export function mediaType(f: PreviewFile, kind: "video" | "audio"): string {
  const known = MEDIA_BY_EXTENSION[extension(f.fileName)];
  if (known?.kind === kind) return known.type;
  const type = f.contentType.toLowerCase().split(";")[0]!.trim();
  return BY_TYPE[type] === kind ? type : kind === "video" ? "video/mp4" : "audio/mpeg";
}

/** A text preview reads at most this many bytes of the file; the download has the rest. */
export const TEXT_PREVIEW_MAX_BYTES = 256 * 1024;

/** A PDF preview draws at most this many pages; the download has the rest. */
export const PDF_PREVIEW_MAX_PAGES = 50;
