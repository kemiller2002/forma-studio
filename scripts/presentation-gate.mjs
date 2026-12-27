// Runs the pinned Forma release's own checker (forma-presentation check) on built
// pages under a policy, and compares its findings with an exact expected list.
// A new finding fails, and so does an expected one that has gone, so a list can
// only describe what the checker says today.
import { spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import { existsSync, readFileSync, writeFileSync } from "node:fs";
import { basename, join, resolve } from "node:path";

export const root = resolve(new URL("..", import.meta.url).pathname);
const forma = join(root, "node_modules/@echelon-foundry/design-system");
const tool = join(forma, "tools/Presentation/cli.mjs");
const registry = join(forma, "dist/presentation/registry.json");
const sha = (file) => createHash("sha256").update(readFileSync(file)).digest("hex");
const readJson = (file) => JSON.parse(readFileSync(file, "utf8"));

const fail = (...lines) => { console.error(lines.join("\n")); process.exit(1); };
const key = (page, rule, message) => `${page}  ${rule}  ${message}`;
const count = (keys) => keys.reduce((counts, k) => new Map([...counts, [k, (counts.get(k) ?? 0) + 1]]), new Map());

// Records the digests of the installed registry and of the page's assets, after a deliberate upgrade.
const pin = (policy, assets) => {
  const pinned = (entries) => entries.map((entry) => ({ ...entry, sha256: sha(join(assets, entry.href)) }));
  const current = readJson(policy);
  const { version } = readJson(join(forma, "package.json"));
  writeFileSync(policy, JSON.stringify({
    ...current,
    registry: { forma: version, sha256: sha(registry) },
    stylesheets: pinned(current.stylesheets),
    scripts: pinned(current.scripts)
  }, null, 2) + "\n");
  console.log(`Pinned Forma ${version} and ${current.stylesheets.length + current.scripts.length} assets in ${policy}`);
};

export const gate = ({ name, script, pages, policy, assets, expected }) => {
  if (![tool, registry].every(existsSync)) fail("The pinned Forma release with the presentation tool is missing. Run npm install first.");
  if (process.argv.includes("--pin")) return pin(policy, assets);

  const run = spawnSync(process.execPath, [tool, "check", pages, "--registry", registry, "--policy", policy, "--json"], { encoding: "utf8", maxBuffer: 64 * 1024 * 1024 });
  // 0: no findings, 3: findings. Anything else means the check did not happen.
  if (![0, 3].includes(run.status)) fail(`forma-presentation did not run (exit ${run.status}).`, run.stdout, run.stderr);
  const { diagnostics } = JSON.parse(run.stdout);

  const found = count(diagnostics.map((d) => key(basename(d.file), d.id, d.message)));
  const wanted = new Map(expected.flatMap(({ rule, message, pages: counts }) => Object.entries(counts).map(([page, n]) => [key(page, rule, message), n])));
  const differences = [...new Set([...found.keys(), ...wanted.keys()])]
    .map((k) => ({ k, found: found.get(k) ?? 0, wanted: wanted.get(k) ?? 0 }))
    .filter((d) => d.found !== d.wanted)
    .map((d) => `  found ${d.found}, expected ${d.wanted}: ${d.k}`);

  if (differences.length) fail(`${name}: findings differ from the expected list in ${script}:`, ...differences, "Fix a new finding. Remove an entry whose finding is gone.");
  console.log(`Forma's checker: ${diagnostics.length} findings on ${name}${diagnostics.length ? `, all expected (${[...new Set(expected.map((e) => e.rule))].join(", ")})` : ""}.`);
};
