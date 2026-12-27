// Forma's checker on the example site that consumes Studio's HTML export, under the
// site's own policy. `npm run html:presentation` installs the site's assets first;
// add `-- --pin` after a deliberate Forma upgrade.
import { join } from "node:path";
import { gate, root } from "./presentation-gate.mjs";

const example = join(root, "examples/html-consumer");
const expected = [
  {
    // A design records a button's label, look and type, not what it does, and Studio has no form
    // component. The export invents neither an action nor a form (docs/HTML-EXPORT.md "Buttons");
    // it names these buttons in its notes. Remove this entry when a design can declare an action.
    rule: "FORMA-P024",
    message: "Button has no effect: it is not a form submit or reset and has no declared action.",
    pages: { "application.html": 1, "branded.html": 1, "echelon.html": 1, "application.embedded.html": 1, "responsive.html": 1 }
  }
];

gate({ name: "the example site", script: "scripts/check-html-presentation.mjs", pages: join(example, "site"), policy: join(example, "forma.policy.json"), assets: join(example, "site"), expected });
