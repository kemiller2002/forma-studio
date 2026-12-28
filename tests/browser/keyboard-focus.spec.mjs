import { expect, test } from "@playwright/test";
import { openStudio, press, status } from "./ui-conformance-helpers.mjs";

// Where the keyboard is after a command takes its own button away (src/kernel/focus.js). The browser would
// drop focus to the page, and the next Tab would start from the top.
const button = (page, name) => page.getByRole("button", { name, exact: true });
const focused = (page) => page.evaluate(() => document.activeElement === document.body ? "nothing" : document.activeElement.getAttribute("aria-label") ?? document.activeElement.textContent.trim());
const structure = (page) => page.getByRole("navigation", { name: "Structure" });

test("removing the last component leaves focus in the Layout panel, and Enter again does nothing", async ({ page }) => {
  await openStudio(page);
  await press(button(page, "Add Layout page"));
  await press(button(page, "Add text"));
  await press(button(page, "Remove: text page-1-text"));
  await expect(status(page)).toContainText("Removed");
  await expect.poll(() => focused(page)).toBe("Layout: Page 1");
  const said = await status(page).textContent();
  await page.keyboard.press("Enter");
  await expect(status(page)).toHaveText(said);
  await page.keyboard.press("Tab");
  await expect.poll(() => focused(page)).toBe("Relaxed");
});

test("deleting a palette slot leaves focus on the palette, not on the next Delete", async ({ page }) => {
  await openStudio(page);
  await press(page.getByRole("list", { name: "Palette slots" }).getByRole("button", { name: "Delete, keep colors" }).first());
  await expect(status(page)).toContainText("Palette slot deleted");
  await expect.poll(() => focused(page)).toMatch(/^(Palette slots|Project)$/);
});

test("each palette button says which slot it deletes, and the Inspector follows the list that fills it", async ({ page }) => {
  await openStudio(page);
  await expect(button(page, "Delete Author highlight")).toHaveText("Delete");
  await expect(button(page, "Delete, keep colors: Author highlight")).toHaveText("Delete, keep colors");
  const headings = await page.getByRole("complementary", { name: "Structure and inspector" }).getByRole("heading", { level: 2 }).allTextContents();
  expect(headings.slice(0, 2)).toEqual(["Structure", "Inspector"]);
});

test("closing the icon picker and cancelling a connection keep the keyboard's place", async ({ page }) => {
  await openStudio(page);
  await press(structure(page).getByRole("button", { name: "Activity: Prepare request, lane Requester", exact: true }));
  await press(button(page, "Choose icon"));
  await press(button(page, "Done"));
  await expect.poll(() => focused(page)).toBe("Inspector");
  await press(button(page, "Connect from selection"));
  await press(button(page, "Cancel connecting"));
  await expect.poll(() => focused(page)).toBe("Add and connect");
});

test("a click on the empty page does not pull focus back", async ({ page }) => {
  await openStudio(page);
  await button(page, "Add item").click();
  await page.mouse.click(700, 100);
  await button(page, "Add item").evaluate((e) => e.blur());
  await page.evaluate(() => document.querySelector("main").append(document.createElement("i")));
  await page.evaluate(() => new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done))));
  expect(await focused(page)).toBe("nothing");
});

test("a browser that cannot place the diagram's items is told so; a current one is not", async ({ page }) => {
  await openStudio(page);
  const notice = page.getByRole("alert").filter({ hasText: "cannot draw the diagram" });
  await expect(notice).toBeHidden();
  await page.addInitScript(() => { const supports = CSS.supports.bind(CSS); CSS.supports = (...query) => !query.join(":").includes("attr(") && supports(...query); });
  await openStudio(page);
  await expect(notice).toBeVisible();
});
