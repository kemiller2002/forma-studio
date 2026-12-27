// Runs the pinned Forma release's own checker (forma-presentation check) on the
// example site that consumes Studio's HTML export, with the site's own policy.
// Every finding must be on the list below, and every entry on the list must still
// be found: a new finding fails, and so does one that has gone, so the list can
// only describe what the checker says today. `npm run html:presentation` installs
// the site's assets first.
import { spawnSync } from "node:child_process";
import { existsSync } from "node:fs";
import { basename, join, resolve } from "node:path";

const root = resolve(new URL("..", import.meta.url).pathname);
const site = join(root, "examples/html-consumer/site");
const policy = join(root, "examples/html-consumer/forma.policy.json");
const forma = join(root, "node_modules/@echelon-foundry/design-system");
const tool = join(forma, "tools/Presentation/cli.mjs");
const registry = join(forma, "dist/presentation/registry.json");

const expected = [
  {
    // A design records a button's label, look and type, not what it does, and Studio has no form
    // component. The export invents neither an action nor a form (docs/HTML-EXPORT.md "Buttons");
    // it names these buttons in its notes. Remove this entry when a design can declare an action.
    rule: "FORMA-P024",
    message: "Button has no effect: it is not a form submit or reset and has no declared action.",
    pages: { "application.html": 1, "branded.html": 1, "echelon.html": 1, "application.embedded.html": 1, "responsive.html": 1 }
  },
  {
    // Believed to be a fault in Forma 2.1.1's checker: Forma's own workflow renderer sets this
    // property on each node, and components.css reads it (.forma-diagram-node). Remove this entry
    // with the Forma release that corrects it.
    rule: "FORMA-P004",
    message: "Inline style sets --forma-diagram-h, which no component in scope reads.",
    pages: { "workflow.html": 5, "workflow.embedded.html": 5, "launch-readiness.workflow.html": 5 }
  }
];

const fail = (...lines) => { console.error(lines.join("\n")); process.exit(1); };
if (![tool, registry].every(existsSync)) fail("The pinned Forma release with the presentation tool is missing. Run npm install first.");

const run = spawnSync(process.execPath, [tool, "check", site, "--registry", registry, "--policy", policy, "--json"], { encoding: "utf8", maxBuffer: 64 * 1024 * 1024 });
// 0: no findings, 3: findings. Anything else means the check did not happen.
if (![0, 3].includes(run.status)) fail(`forma-presentation did not run (exit ${run.status}).`, run.stdout, run.stderr);
const { diagnostics } = JSON.parse(run.stdout);

const key = (page, rule, message) => `${page}  ${rule}  ${message}`;
const found = diagnostics
  .map((d) => key(basename(d.file), d.id, d.message))
  .reduce((counts, k) => new Map([...counts, [k, (counts.get(k) ?? 0) + 1]]), new Map());
const wanted = new Map(expected.flatMap(({ rule, message, pages }) => Object.entries(pages).map(([page, count]) => [key(page, rule, message), count])));

const differences = [...new Set([...found.keys(), ...wanted.keys()])]
  .map((k) => ({ k, found: found.get(k) ?? 0, wanted: wanted.get(k) ?? 0 }))
  .filter((d) => d.found !== d.wanted)
  .map((d) => `  found ${d.found}, expected ${d.wanted}: ${d.k}`);

if (differences.length) {
  fail(
    "The example site's presentation findings differ from the expected list in scripts/check-html-presentation.mjs:",
    ...differences,
    "Fix a new finding in the export. Remove an entry whose finding is gone."
  );
}
console.log(`Forma's checker: ${diagnostics.length} findings on the example site, all expected (${expected.map((e) => e.rule).join(", ")}).`);
