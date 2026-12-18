// PDF.js loads character maps, standard fonts, colour profiles and its WebAssembly image decoders at run time.
// They are copied from the installed package into public/pdfjs, which the app serves itself: nothing comes from a CDN.
import { cpSync } from "node:fs";

const from = new URL("../node_modules/pdfjs-dist/", import.meta.url);
const to = new URL("../public/pdfjs/", import.meta.url);
for (const folder of ["cmaps", "standard_fonts", "wasm", "iccs"]) {
  cpSync(new URL(`${folder}/`, from), new URL(`${folder}/`, to), { recursive: true });
}
