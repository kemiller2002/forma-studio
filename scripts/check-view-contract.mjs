// The editor page against its view contract, with Limen's own checker: every binding names something
// the engine projects, and every event is one the engine accepts from that place on the page.
// (EditorViewContractTests checks the same contract against the engine.)
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { checkPage, formatDiagnostic, parseViewContract } from "../node_modules/@echelon-foundry/limen/dist/tooling/view-contract.js";

const read = (name) => readFileSync(fileURLToPath(new URL(`../src/kernel/${name}`, import.meta.url)), "utf8");
const parsed = parseViewContract(JSON.parse(read("index.view.json")));
if (!parsed.ok) throw new Error(`src/kernel/index.view.json is not a view contract:\n  ${parsed.errors.join("\n  ")}`);

const diagnostics = checkPage("src/kernel/index.html", read("index.html"), parsed.contract);

if (diagnostics.length > 0) {
  console.error(diagnostics.map(formatDiagnostic).join("\n"));
  process.exitCode = 1;
} else console.log(`The editor page matches its view contract (${Object.keys(parsed.contract.view).length} view keys, ${Object.keys(parsed.contract.events).length} events).`);
