// The editor page against its view contract, with Limen's own checker: every binding names something
// the engine projects, and every event is one the engine accepts from that place on the page.
// (EditorViewContractTests checks the same contract against the engine.)
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { checkPage, formatDiagnostic, parseViewContract } from "../node_modules/@echelon-foundry/limen/dist/tooling/view-contract.js";

const read = (name) => readFileSync(fileURLToPath(new URL(`../src/kernel/${name}`, import.meta.url)), "utf8");
const parsed = parseViewContract(JSON.parse(read("index.view.json")));
if (!parsed.ok) throw new Error(`src/kernel/index.view.json is not a view contract:\n  ${parsed.errors.join("\n  ")}`);

// Two lists sit inside the rows of layoutItems. Limen's protocol has no nested lists, so its checker reports
// them and everything bound in their rows. Known and counted exactly; see knownNestedLists in
// EditorViewContractTests.fs. Any other diagnostic, or a change in this count, fails.
const known = { contentFields: 4, propertyChoices: 4 };

const diagnostics = checkPage("src/kernel/index.html", read("index.html"), parsed.contract);
const listLines = read("index.html").split("\n");
const enclosing = (line) => Object.keys(known).find((list) => {
  const start = listLines.findIndex((text) => text.includes(`data-each="${list}"`));
  const end = listLines.findIndex((text, index) => index > start && text.includes("</template>"));
  return line - 1 >= start && line - 1 <= end;
});
const unexpected = diagnostics.filter((diagnostic) => enclosing(diagnostic.line) === undefined);
const counted = Object.fromEntries(Object.keys(known).map((list) => [list, diagnostics.filter((d) => enclosing(d.line) === list).length]));
const changed = Object.keys(known).filter((list) => counted[list] !== known[list]);

if (unexpected.length + changed.length > 0) {
  console.error([...unexpected, ...diagnostics.filter((d) => changed.includes(enclosing(d.line)))].map(formatDiagnostic).join("\n"));
  console.error(`Known nested-list diagnostics: expected ${JSON.stringify(known)}, found ${JSON.stringify(counted)}.`);
  process.exitCode = 1;
} else console.log(`The editor page matches its view contract (${Object.keys(parsed.contract.view).length} view keys, ${Object.keys(parsed.contract.events).length} events; ${diagnostics.length} known nested-list diagnostics).`);
