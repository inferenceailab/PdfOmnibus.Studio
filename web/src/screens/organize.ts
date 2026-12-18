import { runTool, ProblemError, type ToolInfo } from "../api";
import { h, icon, replace } from "../dom";
import { glyphs } from "../icons";
import { openPdf, previewProblem, renderPage, type PDFDocumentProxy } from "../pdf";
import { dropArea, problemBox, resultHead, runner, toolPage } from "../ui";
import { doneLabel, plural } from "../words";

const maxPages = 400;

interface Card {
  page: number;
  rotate: number;
  removed: boolean;
  element: HTMLLIElement;
  canvasHolder: HTMLElement;
}

/** The page editor: every page as a thumbnail, to drag into a new order, turn or take out. */
export function organizeScreen(root: HTMLElement, tool: ToolInfo): void {
  let file: File | null = null;
  let cards: Card[] = [];
  let dragged: Card | null = null;
  let pdf: PDFDocumentProxy | null = null;

  const left = h("div");
  const summary = h("p", { class: "help", "aria-live": "polite" });
  const results = h("div");
  const { button, status } = runner(
    "Save the new order",
    () => {
      const kept = cards.filter((c) => !c.removed);
      if (!file || kept.length === 0) {
        return Promise.reject(new ProblemError("Keep at least one page.", 0));
      }

      return runTool(tool.id, [file], { pages: JSON.stringify(kept.map((c) => ({ page: c.page, rotate: c.rotate }))) });
    },
    (output) => resultHead(output, doneLabel(tool.id)),
    results,
  );

  const grid = h("ol", { class: "pages", "aria-label": "Pages, in their new order" });
  const startOver = h("button", { class: "button quiet", type: "button", onclick: () => file && void showPages(file) }, "Start over");
  const another = h("button", { class: "button quiet", type: "button", onclick: () => chooseAnother() }, "Choose another file");

  const describe = () => {
    const kept = cards.filter((c) => !c.removed).length;
    const removed = cards.length - kept;
    const moved = cards.some((c, i) => c.page !== i + 1);
    const turned = cards.some((c) => c.rotate !== 0);
    summary.textContent = cards.length === 0 ? "" : `${plural(kept, "page")} kept${removed ? `, ${removed} taken out` : ""}${moved ? ", order changed" : ""}${turned ? ", some turned" : ""}.`;
    button.disabled = !file || kept === 0;
    startOver.hidden = another.hidden = !file;
    cards.forEach((card, i) => {
      card.element.querySelector<HTMLButtonElement>("[data-move=earlier]")!.disabled = i === 0;
      card.element.querySelector<HTMLButtonElement>("[data-move=later]")!.disabled = i === cards.length - 1;
    });
  };

  const reorder = (from: number, to: number) => {
    const [card] = cards.splice(from, 1);
    cards.splice(to, 0, card!);
    grid.append(...cards.map((c) => c.element));
    describe();
  };

  const turn = (card: Card, by: number) => {
    card.rotate = (((card.rotate + by) % 360) + 360) % 360;
    const canvas = card.canvasHolder.querySelector("canvas");
    if (canvas) {
      canvas.style.transform = turned(canvas, card.rotate);
    }

    describe();
  };

  const makeCard = (page: number): Card => {
    const canvasHolder = h("div", { class: "sheet" });
    const element = h("li", { class: "page-card marks", draggable: true });
    const card: Card = { page, rotate: 0, removed: false, element, canvasHolder };
    const toggle = h("button", { class: "icon-button", type: "button", title: "Take out", "aria-label": `Take out page ${page}`, "aria-pressed": "false" }, icon(glyphs.close));
    toggle.addEventListener("click", () => {
      card.removed = !card.removed;
      element.classList.toggle("removed", card.removed);
      toggle.setAttribute("aria-pressed", String(card.removed));
      toggle.title = card.removed ? "Put back" : "Take out";
      toggle.setAttribute("aria-label", `${card.removed ? "Put back" : "Take out"} page ${page}`);
      describe();
    });

    element.append(
      canvasHolder,
      h("span", { class: "caption" }, `Page ${page}`),
      h(
        "div",
        { class: "page-tools" },
        h("button", { class: "icon-button", type: "button", title: "Turn left", "aria-label": `Turn page ${page} left`, onclick: () => turn(card, -90) }, icon(glyphs.turnLeft)),
        h("button", { class: "icon-button", type: "button", title: "Turn right", "aria-label": `Turn page ${page} right`, onclick: () => turn(card, 90) }, icon(glyphs.turnRight)),
        h("button", { class: "icon-button", type: "button", title: "Move earlier", "aria-label": `Move page ${page} earlier`, "data-move": "earlier", onclick: () => reorder(cards.indexOf(card), cards.indexOf(card) - 1) }, icon(glyphs.back)),
        h("button", { class: "icon-button", type: "button", title: "Move later", "aria-label": `Move page ${page} later`, "data-move": "later", onclick: () => reorder(cards.indexOf(card), cards.indexOf(card) + 1) }, icon([`M9 5l7 7-7 7`])),
        toggle,
      ),
    );

    element.addEventListener("dragstart", (e) => {
      dragged = card;
      element.classList.add("dragged");
      e.dataTransfer?.setData("text/plain", String(page));
      if (e.dataTransfer) {
        e.dataTransfer.effectAllowed = "move";
      }
    });
    element.addEventListener("dragend", () => {
      dragged = null;
      element.classList.remove("dragged");
      grid.querySelectorAll(".drop-before").forEach((el) => el.classList.remove("drop-before"));
    });
    element.addEventListener("dragover", (e) => {
      if (!dragged || dragged === card) {
        return;
      }

      e.preventDefault();
      grid.querySelectorAll(".drop-before").forEach((el) => el.classList.remove("drop-before"));
      element.classList.add("drop-before");
    });
    element.addEventListener("drop", (e) => {
      e.preventDefault();
      if (dragged && dragged !== card) {
        const from = cards.indexOf(dragged);
        let to = cards.indexOf(card);
        if (from < to) {
          to -= 1;
        }

        reorder(from, to);
      }
    });
    return card;
  };

  const showPages = async (chosen: File) => {
    file = chosen;
    cards = [];
    replace(results);
    replace(grid);
    replace(left, h("section", { class: "light-table", "aria-label": `Pages of ${chosen.name}` }, h("p", { class: "help" }, "Reading the pages…")));
    try {
      await pdf?.loadingTask.destroy();
      pdf = await openPdf(chosen);
    } catch (error) {
      file = null;
      replace(left, dropArea(tool, (files) => void (files[0] && showPages(files[0]))), h("p", {}, previewProblem(error)));
      describe();
      return;
    }

    if (pdf.numPages > maxPages) {
      replace(left, dropArea(tool, (files) => void (files[0] && showPages(files[0]))), problemBox(new ProblemError(`This file has ${pdf.numPages} pages; the page editor shows at most ${maxPages}. Use "Remove pages" or "Extract pages" instead.`, 0)));
      file = null;
      describe();
      return;
    }

    cards = Array.from({ length: pdf.numPages }, (_, i) => makeCard(i + 1));
    grid.append(...cards.map((c) => c.element));
    replace(
      left,
      h(
        "section",
        { class: "light-table", "aria-label": `Pages of ${chosen.name}` },
        h("p", { class: "help" }, `${chosen.name}: drag pages into a new order, or use the buttons under each page.`),
        h("div", { style: "height: 16px" }),
        grid,
      ),
    );
    describe();

    // Draw thumbnails as they scroll into view.
    const document = pdf;
    const observer = new IntersectionObserver((entries) => {
      for (const entry of entries) {
        if (!entry.isIntersecting) {
          continue;
        }

        observer.unobserve(entry.target);
        const card = cards.find((c) => c.element === entry.target);
        if (card) {
          void renderPage(document, card.page, 140).then(({ canvas }) => {
            canvas.style.transform = turned(canvas, card.rotate);
            replace(card.canvasHolder, canvas);
          });
        }
      }
    }, { rootMargin: "400px" });
    cards.forEach((c) => observer.observe(c.element));
  };

  const chooseAnother = () => {
    file = null;
    cards = [];
    replace(results);
    replace(left, dropArea(tool, (files) => void (files[0] && showPages(files[0]))));
    describe();
  };

  replace(left, dropArea(tool, (files) => void (files[0] && showPages(files[0]))));
  toolPage(
    root,
    tool,
    h(
      "div",
      { class: "workspace wide" },
      left,
      h(
        "aside",
        { class: "panel", "aria-label": "Save" },
        h("p", {}, "Pages you take out stay in the list, greyed, until you save: click again to put them back."),
        summary,
        button,
        status,
        startOver,
        another,
      ),
    ),
    results,
  );
  describe();
}

/** A thumbnail turned a quarter is as wide as it was tall: shrink it so it still fits its sheet. */
function turned(canvas: HTMLCanvasElement, rotate: number): string {
  const ratio = rotate % 180 === 0 ? 1 : Math.min(canvas.width / canvas.height, canvas.height / canvas.width);
  return `rotate(${rotate}deg) scale(${ratio.toFixed(3)})`;
}
