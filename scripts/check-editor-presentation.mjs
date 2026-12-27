// Forma's checker on the built editor page, under the editor's own policy and view
// contract. Run after `npm run app:build`; add `-- --pin` after a deliberate Forma
// upgrade or a change to main.js.
import { join } from "node:path";
import { gate, root } from "./presentation-gate.mjs";

const app = join(root, "app-dist");
const page = (count) => ({ "index.html": count });
const expected = [
  // The two download buttons act through workflows.js: Limen 0.9.1 has no way to save a file, so
  // there is no event to declare. Goes when Limen has one.
  { rule: "FORMA-P024", message: "Button has no effect: it is not a form submit or reset and has no declared action.", pages: page(2) }
];

gate({ name: "the editor page", script: "scripts/check-editor-presentation.mjs", pages: join(app, "index.html"), policy: join(root, "src/kernel/forma.policy.json"), assets: app, expected });
