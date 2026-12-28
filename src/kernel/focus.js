// Focus repair: browser plumbing with no application meaning.
//
// When the engine's next state no longer has the control that was just used
// ("Remove", "Done", "Cancel connecting"), Limen takes its element away and the
// browser drops focus to the page itself, so a keyboard or screen-reader user
// starts again from the top. Limen has no focus support, so this adapter puts
// focus on the closest region that is left and has a name: its heading, or the
// region itself. It never picks another button: a repeated Enter must not run
// a command nobody chose.
const usable = (element) => element.isConnected && element.checkVisibility();

const ancestorsOf = (element) =>
  element?.parentElement ? [element.parentElement, ...ancestorsOf(element.parentElement)] : [];

const headingOf = (region) => {
  const id = region.getAttribute("aria-labelledby");
  return id ? region.ownerDocument.getElementById(id) : null;
};
const targetIn = (region) =>
  [headingOf(region), region.hasAttribute("aria-label") ? region : null].find((e) => e && usable(e)) ?? null;

// The ancestors are read while the control is still in the page.
export const restingPlace = (control, ancestors) =>
  usable(control) ? control : ancestors.filter(usable).map(targetIn).find(Boolean) ?? null;

export const installFocusRepair = (root = document) => {
  let last = null;
  root.addEventListener("focusin", ({ target }) => { last = { control: target, ancestors: ancestorsOf(target) }; });
  // A press on empty page area leaves no control in use.
  root.addEventListener("pointerdown", ({ target }) => { if (!target.closest?.("button, a, input, select, textarea, label, [tabindex]")) last = null; });
  const repair = () => {
    if (!last || root.activeElement !== root.body) return;
    const target = restingPlace(last.control, last.ancestors);
    if (!target) return;
    if (target !== last.control && !target.hasAttribute("tabindex")) target.tabIndex = -1;
    target.focus({ preventScroll: usable(last.control) });
  };
  new MutationObserver(() => requestAnimationFrame(repair))
    .observe(root.body, { childList: true, subtree: true, attributes: true, attributeFilter: ["hidden"] });
};
