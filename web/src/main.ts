import "@fontsource/atkinson-hyperlegible-next/400.css";
import "@fontsource/atkinson-hyperlegible-next/600.css";
import "@fontsource/atkinson-hyperlegible-next/700.css";
import "@fontsource/atkinson-hyperlegible-next/800.css";
import "@fontsource/atkinson-hyperlegible-mono/400.css";
import "./styles.css";

import { listTools, type ToolInfo } from "./api";
import { h, replace } from "./dom";
import { fillFormScreen } from "./screens/fill-form";
import { homeScreen } from "./screens/home";
import { organizeScreen } from "./screens/organize";
import { pipelineScreen } from "./screens/pipeline";
import { redactScreen } from "./screens/redact";
import { toolScreen, unavailableScreen } from "./screens/tool";
import { problemBox } from "./ui";

const app = document.getElementById("app")!;

const screens: Record<ToolInfo["screen"], (root: HTMLElement, tool: ToolInfo, tools: ToolInfo[]) => void> = {
  generic: toolScreen,
  organize: organizeScreen,
  redact: redactScreen,
  "fill-form": fillFormScreen,
  pipeline: pipelineScreen,
};

// Routes: #/ for the tools, #/tool/{id} for one tool. Hash routes need nothing from the server.
async function route(): Promise<void> {
  let tools: ToolInfo[];
  try {
    tools = await listTools();
  } catch (error) {
    replace(app, h("main", { class: "shell" }, h("div", { class: "ask" }, h("h1", {}, "PdfOmnibus Studio"), problemBox(error))));
    return;
  }

  const id = /^#\/tool\/([\w-]+)$/.exec(location.hash)?.[1];
  const tool = tools.find((t) => t.id === id);
  if (tool) {
    document.title = `${tool.name} – PdfOmnibus Studio`;
    (tool.unavailable ? unavailableScreen : screens[tool.screen])(app, tool, tools);
  } else {
    document.title = "PdfOmnibus Studio";
    homeScreen(app, tools);
  }

  window.scrollTo(0, 0);
  app.querySelector<HTMLElement>("h1")?.focus({ preventScroll: true });
}

window.addEventListener("hashchange", () => void route());
void route();
