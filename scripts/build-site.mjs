// Builds the marketing site (site-dist) from site/index.forma.
// The page is not written as HTML: Forma's presentation tool compiles it from the marketing
// composition library of the pinned Forma release, then checks the result against that release's
// registry and site/forma.policy.json, which pins every stylesheet the page may load by SHA-256.
// The tool, the library and the registry all come from the installed package; nothing is copied
// into this repository. The build needs the .NET SDK 10.0 (the tool is F# and builds on first use).
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { copyVerifiedTheme } from "./echelon-theme.mjs";

const source = path.resolve("site");
const output = path.resolve("site-dist");
const forma = path.resolve("node_modules/@echelon-foundry/design-system-next");
const policy = path.join(source, "forma.policy.json");
const registry = path.join(forma, "dist/presentation/registry.json");
const tool = path.join(forma, "tools/Presentation/cli.mjs");

const presentation = (...args) => execFileSync(process.execPath, [tool, ...args, "--registry", registry, "--policy", policy], { stdio: "inherit" });
const require = (condition, message) => { if (!condition) throw new Error(message); };

require(fs.existsSync(tool) && fs.existsSync(registry), "The pinned Forma release with the presentation tool is missing. Run npm install first.");

fs.rmSync(output, { recursive: true, force: true });
fs.mkdirSync(path.join(output, "assets/forma"), { recursive: true });
fs.copyFileSync(path.join(source, "CNAME"), path.join(output, "CNAME"));
fs.copyFileSync(path.join(forma, "dist/marketing/forma-marketing.css"), path.join(output, "assets/forma/forma-marketing.css"));
// The Echelon brand, from the installed, pinned @echelon-foundry/echelon-theme: only the files
// vendor/echelon-theme/MANIFEST.json records, each verified against its digest, and of those only
// what this page loads. The check below refuses any stylesheet in site-dist the policy does not name.
copyVerifiedTheme(path.join(output, "assets/theme"), (name) => name.startsWith("fonts/") || ["echelon-marketing.css", "echelon-fonts.css"].includes(name));

presentation("compile", path.join(source, "index.forma"), "--lib", path.join(forma, "compositions/marketing.forma"), "--out", output);
presentation("check", output);

const html = fs.readFileSync(path.join(output, "index.html"), "utf8");
require(fs.readFileSync(path.join(output, "CNAME"), "utf8").trim() === "forma-studio.echelonfoundry.com", "custom domain contract missing");
require(html.includes("assets/forma/forma-marketing.css"), "marketing site does not consume Forma CSS");
require(html.includes('name="viewport"'), "mobile viewport metadata missing");
require(html.includes('href="./app/"'), "the site does not link to the editor at ./app/");

console.log("Forma Studio marketing site built at site-dist/");
