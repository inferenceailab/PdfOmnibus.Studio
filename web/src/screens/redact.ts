import { ProblemError, runTool, type ToolInfo, type ToolOutput } from "../api";
import { h, icon, replace, type Child } from "../dom";
import { glyphs } from "../icons";
import { openPdf, previewProblem, renderPage, type PDFDocumentProxy, type PageViewport } from "../pdf";
import { dropArea, notice, optionsForm, resultHead, runner, toolPage } from "../ui";
import { plural } from "../words";

interface Area {
  page: number;
  box: HTMLElement;
  left: number;
  top: number;
  width: number;
  height: number;
  viewport: PageViewport;
}

/** Redaction: draw boxes on the pages and list text; the result says whether any of the text is still there. */
export function redactScreen(root: HTMLElement, tool: ToolInfo): void {
  let file: File | null = null;
  let pdf: PDFDocumentProxy | null = null;
  let areas: Area[] = [];

  const form = optionsForm(tool, ["areas"]);
  const left = h("div");
  const count = h("p", { class: "help", "aria-live": "polite" });
  const results = h("div");
  const clear = h("button", { class: "button quiet", type: "button", hidden: true }, "Clear the drawn areas");
  const another = h("button", { class: "button quiet", type: "button", hidden: true, onclick: () => {
    file = null;
    areas = [];
    replace(results);
    replace(left, dropArea(tool, (files) => void (files[0] && showPages(files[0]))));
    describe();
  } }, "Choose another file");

  const describe = () => {
    count.textContent = areas.length ? `${plural(areas.length, "area")} drawn.` : file ? "Drag on a page to draw an area to remove." : "";
    clear.hidden = areas.length === 0;
    another.hidden = !file;
    button.disabled = !file;
  };

  const { button, status } = runner(
    "Redact",
    () => {
      const values = form.values();
      if (!file) {
        return Promise.reject(new ProblemError("Add a file first.", 0));
      }

      if (!values.terms && areas.length === 0) {
        return Promise.reject(new ProblemError("List text to remove, or draw an area on a page.", 0));
      }

      values.areas = JSON.stringify(areas.map(toPdf));
      return runTool(tool.id, [file], values);
    },
    (output) => verdict(output, form.values().terms),
    results,
  );

  clear.addEventListener("click", () => {
    areas.forEach((a) => a.box.remove());
    areas = [];
    describe();
  });

  const showPages = async (chosen: File) => {
    file = chosen;
    areas = [];
    replace(results);
    try {
      await pdf?.loadingTask.destroy();
      pdf = await openPdf(chosen);
    } catch (error) {
      file = null;
      replace(left, dropArea(tool, (files) => void (files[0] && showPages(files[0]))), h("p", {}, previewProblem(error)));
      describe();
      return;
    }

    const stack = h("div", { class: "page-stack" });
    const width = Math.min(820, Math.max(280, left.clientWidth - 40));
    const document = pdf;
    const frames: HTMLElement[] = [];
    for (let n = 1; n <= document.numPages; n++) {
      const frame = h("div", { class: "page-frame", "data-page": n, "aria-label": `Page ${n}`, role: "group" }, h("span", { class: "page-number" }, `Page ${n}`));
      frame.style.width = `${width}px`;
      frame.style.height = `${Math.round(width * 1.3)}px`;
      frames.push(frame);
      stack.appendChild(frame);
    }

    const observer = new IntersectionObserver((entries) => {
      for (const entry of entries) {
        if (entry.isIntersecting) {
          observer.unobserve(entry.target);
          const n = Number((entry.target as HTMLElement).dataset.page);
          void renderPage(document, n, width).then(({ canvas, viewport }) => {
            const frame = entry.target as HTMLElement;
            frame.style.height = "";
            frame.prepend(canvas);
            frame.appendChild(overlay(n, viewport));
          });
        }
      }
    }, { rootMargin: "800px" });
    frames.forEach((f) => observer.observe(f));

    replace(left, h("section", { class: "light-table", "aria-label": `Pages of ${chosen.name}` }, h("p", { class: "help" }, `${chosen.name}: drag across a page to mark an area. Everything under it is removed, text and images alike.`), h("div", { style: "height: 32px" }), stack));
    describe();
  };

  /** The layer on a page that boxes are drawn on, with the pointer. */
  const overlay = (page: number, viewport: PageViewport) => {
    const layer = h("div", { class: "overlay" });
    let start: { x: number; y: number } | null = null;
    let current: HTMLElement | null = null;
    const point = (e: PointerEvent) => {
      const rect = layer.getBoundingClientRect();
      return { x: Math.max(0, Math.min(rect.width, e.clientX - rect.left)), y: Math.max(0, Math.min(rect.height, e.clientY - rect.top)) };
    };

    layer.addEventListener("pointerdown", (e) => {
      if (e.button !== 0 || (e.target as HTMLElement).closest("button")) {
        return;
      }

      layer.setPointerCapture(e.pointerId);
      start = point(e);
      current = h("div", { class: "box" });
      layer.appendChild(current);
    });
    layer.addEventListener("pointermove", (e) => {
      if (!start || !current) {
        return;
      }

      const p = point(e);
      Object.assign(current.style, { left: `${Math.min(p.x, start.x)}px`, top: `${Math.min(p.y, start.y)}px`, width: `${Math.abs(p.x - start.x)}px`, height: `${Math.abs(p.y - start.y)}px` });
    });
    layer.addEventListener("pointerup", (e) => {
      if (!start || !current) {
        return;
      }

      const p = point(e);
      const area: Area = { page, box: current, left: Math.min(p.x, start.x), top: Math.min(p.y, start.y), width: Math.abs(p.x - start.x), height: Math.abs(p.y - start.y), viewport };
      start = null;
      current = null;
      if (area.width < 4 || area.height < 4) {
        area.box.remove();
        return;
      }

      area.box.appendChild(
        h("button", { type: "button", title: "Remove this area", "aria-label": `Remove an area on page ${page}`, onclick: () => {
          area.box.remove();
          areas = areas.filter((a) => a !== area);
          describe();
        } }, icon(glyphs.close)),
      );
      areas.push(area);
      describe();
    });
    return layer;
  };

  replace(left, dropArea(tool, (files) => void (files[0] && showPages(files[0]))));
  toolPage(
    root,
    tool,
    h("div", { class: "workspace wide" }, left, h("aside", { class: "panel", "aria-label": "Options" }, form.element, count, clear, button, status, another)),
    results,
  );
  describe();
}

/** An area in the page's own coordinates: PDF points, y going up, whatever the page's rotation. */
function toPdf(area: Area): { page: number; x: number; y: number; width: number; height: number } {
  const [x1, y1] = area.viewport.convertToPdfPoint(area.left, area.top) as [number, number];
  const [x2, y2] = area.viewport.convertToPdfPoint(area.left + area.width, area.top + area.height) as [number, number];
  return { page: area.page, x: Math.min(x1, x2), y: Math.min(y1, y2), width: Math.abs(x2 - x1), height: Math.abs(y2 - y1) };
}

function verdict(output: ToolOutput, terms: string | undefined): Child[] {
  const r = (output.report ?? {}) as { stillFound?: string[]; warnings?: string[]; glyphsRemoved?: number; images?: number; annotationsRemoved?: number; fieldsRemoved?: number; marked?: number };
  const listed = (terms ?? "").split("\n").map((t) => t.trim()).filter(Boolean);
  const still = r.stillFound ?? [];
  const removed = [
    r.glyphsRemoved ? plural(r.glyphsRemoved, "character") : null,
    r.images ? plural(r.images, "image") : null,
    r.annotationsRemoved ? plural(r.annotationsRemoved, "comment or link", "comments and links") : null,
    r.fieldsRemoved ? plural(r.fieldsRemoved, "form field") : null,
  ].filter(Boolean);

  return resultHead(
    output,
    "Redacted",
    listed.length === 0
      ? null
      : still.length === 0
        ? notice("good", `Checked: the redacted file no longer contains ${listed.length === 1 ? `"${listed[0]}"` : `any of the ${listed.length} terms you listed`}.`)
        : notice("bad", `Still in the redacted file: ${still.map((s) => `"${s}"`).join(", ")}. It may be drawn in a way the text search can't reach. Check the file before you share it.`),
    r.marked === 0 && listed.length > 0 ? notice("bad", "None of the text you listed was found on the pages.") : null,
    h("p", {}, removed.length ? `Removed: ${removed.join(", ")}.` : "Nothing on the pages was under the marks."),
    (r.warnings?.length ?? 0) > 0 && h("div", {}, h("p", {}, "Where the removed text may still show:"), h("ul", {}, r.warnings!.map((w) => h("li", {}, w)))),
  );
}
