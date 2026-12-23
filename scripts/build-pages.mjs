// Assembles what GitHub Pages serves: the marketing site (site-dist, from build-site.mjs) with the
// Studio editor (app-dist, from build-app.mjs) under app/. Both must be built first; this only composes.
// The editor's own addresses are all relative, so it runs under app/ unchanged.
import { cpSync, existsSync, readFileSync, rmSync } from "node:fs";
import { resolve } from "node:path";

const root = resolve(new URL("..", import.meta.url).pathname);
const site = resolve(root, "site-dist");
const app = resolve(root, "app-dist");
const target = resolve(site, "app");

const required = { [site]: ["index.html", "CNAME"], [app]: ["index.html", "main.js", "_framework/dotnet.js", "limen/index.js"] };
const missing = Object.entries(required).flatMap(([dir, files]) => files.filter(file => !existsSync(resolve(dir, file))).map(file => resolve(dir, file)));
if (missing.length > 0) throw new Error(`Build the site and the editor first (npm run site:build && npm run app:build). Missing: ${missing.join(", ")}`);

// An address that starts at the host's root would leave app/; refuse it here, not after it is published.
const rooted = [...readFileSync(resolve(app, "index.html"), "utf8").matchAll(/\b(?:src|href)="(\/[^"]*)"/g)].map(([, address]) => address);
if (rooted.length > 0) throw new Error(`The editor's page uses addresses that start at the host root: ${rooted.join(", ")}`);
if (!readFileSync(resolve(site, "index.html"), "utf8").includes('href="./app/"')) throw new Error("The site does not link to the editor at ./app/");

rmSync(target, { recursive: true, force: true });
cpSync(app, target, { recursive: true });
console.log(`Pages site assembled at ${site} with the editor under app/`);
