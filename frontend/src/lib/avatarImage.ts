/**
 * Profile pictures (#139) are cropped and scaled in the browser before upload: the server stores a small square
 * (a few dozen KB) instead of a phone photo, and it never decodes images itself.
 */
export const AVATAR_SIZE = 256;

/** What the picker takes before scaling down: a big phone photo fits, a video someone picked by mistake doesn't. */
export const AVATAR_SOURCE_MAX_BYTES = 25 * 1024 * 1024;

/** The largest centred square of a width x height image, in source pixels. */
export function centreSquare(width: number, height: number): { x: number; y: number; side: number } {
  const side = Math.min(width, height);
  return { x: Math.floor((width - side) / 2), y: Math.floor((height - side) / 2), side };
}

const encode = (canvas: HTMLCanvasElement, type: string, quality?: number) =>
  new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, type, quality));

/**
 * The centre square of an image file, scaled to AVATAR_SIZE. WebP where the browser can encode it, else PNG (both
 * keep transparency and stay well under the server's 512 KB). Throws when the browser can't decode the file.
 */
export async function toAvatar(file: Blob): Promise<Blob> {
  const bitmap = await createImageBitmap(file, { imageOrientation: "from-image" });
  try {
    const { x, y, side } = centreSquare(bitmap.width, bitmap.height);
    const canvas = document.createElement("canvas");
    canvas.width = canvas.height = AVATAR_SIZE;
    const context = canvas.getContext("2d");
    if (!context) throw new Error("No canvas");
    context.imageSmoothingQuality = "high";
    context.drawImage(bitmap, x, y, side, side, 0, 0, AVATAR_SIZE, AVATAR_SIZE);
    // A browser that can't make WebP quietly returns PNG for it; ask for PNG outright then.
    const webp = await encode(canvas, "image/webp", 0.9);
    const blob = webp?.type === "image/webp" ? webp : await encode(canvas, "image/png");
    if (!blob) throw new Error("No image");
    return blob;
  } finally {
    bitmap.close();
  }
}
