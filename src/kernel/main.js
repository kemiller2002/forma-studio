// The only browser wiring: Limen kernel + WebAssembly transport + gesture, focus and workflow adapters.
import { BrowserKernel } from "./limen/index.js";
import { createStudioTransport, studioExports } from "./transport.js";
import { installGestures } from "./gestures.js";
import { installFocusRepair } from "./focus.js";
import { installWorkflows } from "./workflows.js";

// Bridge mechanism diagnostics only (never domain meaning).
const diagnostics = {
  report(event) {
    if (event.kind === "BridgeError") {
      console.error(`Limen ${event.phase} error: ${event.detail}`);
      document.documentElement.dataset.studioBridgeError = event.phase;
    }
  }
};

// The diagram reads its geometry from attributes (src/kernel/README.md). A browser that cannot do that
// would pile every item in one corner, so the page says so instead of looking broken.
document.getElementById("browser-notice").hidden = CSS.supports("width: attr(data-width px)");

installGestures(document);
installFocusRepair(document);
await new BrowserKernel(createStudioTransport(), document, diagnostics).start();
await installWorkflows(document, studioExports());
document.documentElement.dataset.studioReady = "true";
