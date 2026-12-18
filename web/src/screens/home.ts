import type { ToolInfo } from "../api";
import { h, icon, replace } from "../dom";
import { toolIcon } from "../icons";
import { topBar } from "../ui";

/** The tools by category, with a search that narrows them as you type. Enter opens the first match. */
export function homeScreen(root: HTMLElement, tools: ToolInfo[]): void {
  const visible = tools.filter((t) => !t.hidden);
  const categories = [...new Set(visible.map((t) => t.category))];
  const catalog = h("div", { class: "catalog" });
  const empty = h("p", { class: "empty", hidden: true, role: "status" });

  const search = h("input", {
    type: "search",
    id: "find",
    placeholder: "Merge, redact, sign…",
    autocomplete: "off",
    "aria-describedby": "find-help",
  });

  const draw = () => {
    const words = search.value.toLowerCase().split(/\s+/).filter(Boolean);
    const matches = visible.filter((t) => words.every((w) => `${t.name} ${t.description} ${t.category}`.toLowerCase().includes(w)));
    replace(catalog);
    for (const category of categories) {
      const inCategory = matches.filter((t) => t.category === category);
      if (inCategory.length === 0) {
        continue;
      }

      catalog.appendChild(
        h(
          "section",
          { "aria-labelledby": `cat-${category}` },
          h("h2", { id: `cat-${category}` }, category),
          h(
            "ul",
            { class: "tools" },
            inCategory.map((tool) =>
              h(
                "li",
                {},
                h(
                  "a",
                  { class: tool.unavailable ? "tool marks unavailable" : "tool marks", href: `#/tool/${tool.id}` },
                  icon(toolIcon(tool.id)),
                  h("strong", {}, tool.name),
                  h("span", {}, tool.description),
                  tool.unavailable && h("em", {}, "Not on this server"),
                ),
              ),
            ),
          ),
        ),
      );
    }

    empty.hidden = matches.length > 0;
    empty.textContent = matches.length > 0 ? "" : `No tool matches "${search.value}". Try a shorter word, such as "page" or "password".`;
    return matches;
  };

  search.addEventListener("input", () => void draw());
  search.addEventListener("keydown", (e) => {
    if (e.key === "Enter") {
      const first = draw()[0];
      if (first) {
        location.hash = `#/tool/${first.id}`;
      }
    }
  });

  replace(
    root,
    h(
      "div",
      { class: "shell" },
      topBar(),
      h(
        "main",
        {},
        h(
          "section",
          { class: "ask" },
          h("h1", { tabindex: -1 }, "What should happen to your PDF?"),
          h("p", { id: "find-help" }, "Every tool runs on this server. Files are processed in memory and deleted as soon as the result is sent."),
          h("div", { class: "search marks" }, h("label", { for: "find", class: "visually-hidden" }, "Find a tool"), search),
        ),
        empty,
        catalog,
      ),
      h(
        "footer",
        { class: "footer" },
        h("p", {}, "PdfOmnibus Studio is free software under the MIT license, built on the PdfOmnibus library. Every tool is also an API call: ", h("a", { href: "/api/tools" }, "GET /api/tools"), " lists them."),
      ),
    ),
  );
  draw();
}
