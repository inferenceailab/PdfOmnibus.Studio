// PDF.js, for drawing pages in the browser: thumbnails, the page editor and the redaction view. The server never turns
// pages into images.

import { getDocument, GlobalWorkerOptions, type PDFDocumentProxy, type PageViewport } from "pdfjs-dist";
import workerUrl from "pdfjs-dist/build/pdf.worker.min.mjs?url";

GlobalWorkerOptions.workerSrc = workerUrl;

export type { PDFDocumentProxy, PageViewport };

/** Opens a PDF from a file or blob. PDF.js takes the bytes over, so each call reads them anew. */
export async function openPdf(file: Blob): Promise<PDFDocumentProxy> {
  const data = new Uint8Array(await file.arrayBuffer());
  return getDocument({
    data,
    cMapUrl: "/pdfjs/cmaps/",
    cMapPacked: true,
    standardFontDataUrl: "/pdfjs/standard_fonts/",
    wasmUrl: "/pdfjs/wasm/",
    iccUrl: "/pdfjs/iccs/",
    enableXfa: false,
  }).promise;
}

export interface RenderedPage {
  canvas: HTMLCanvasElement;
  /** Maps the canvas's CSS pixels to the page's coordinates. */
  viewport: PageViewport;
}

/** Draws a page into a new canvas the given number of CSS pixels wide, sharp on high-density screens. */
export async function renderPage(document: PDFDocumentProxy, pageNumber: number, width: number): Promise<RenderedPage> {
  const page = await document.getPage(pageNumber);
  const natural = page.getViewport({ scale: 1 });
  const viewport = page.getViewport({ scale: width / natural.width });
  const density = Math.min(window.devicePixelRatio || 1, 2);
  const canvas = window.document.createElement("canvas");
  canvas.width = Math.floor(viewport.width * density);
  canvas.height = Math.floor(viewport.height * density);
  canvas.style.width = `${Math.floor(viewport.width)}px`;
  canvas.style.height = `${Math.floor(viewport.height)}px`;
  await page.render({ canvas, viewport, transform: density === 1 ? undefined : [density, 0, 0, density, 0, 0] }).promise;
  page.cleanup();
  return { canvas, viewport };
}

/** Why a preview failed, in words for the page. */
export function previewProblem(error: unknown): string {
  const name = error instanceof Error ? error.name : "";
  return name === "PasswordException" ? "The preview needs the file's password." : "This file can't be previewed, but the tools may still read it.";
}
