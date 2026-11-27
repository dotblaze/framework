/*! DotBlaze same-origin page navigation | MIT License */
(() => {
  "use strict";
  const loaded = new Set([...document.scripts].filter(s => s.src).map(s => s.src));
  const identify = () => crypto.randomUUID?.() ?? Date.now().toString(36) + Math.random().toString(36).slice(2);
  let pageId = history.state?.livePage ?? identify(), pending;
  history.replaceState({ ...history.state, livePage: pageId }, "");

  async function navigate(href, pop = false) {
    const url = new URL(href, location.href);
    if (url.origin !== location.origin) { location.href = url.href; return; }
    pending?.abort();
    const controller = pending = new AbortController();
    const event = new CustomEvent("live:navigating", { cancelable: true, detail: { url: url.href } });
    if (!document.dispatchEvent(event)) return;
    try {
      const response = await fetch(url, { signal: controller.signal, headers: { "X-Live-Navigate": "true", "Accept": "text/html" } });
      if (new URL(response.url).origin !== location.origin) { location.href = response.url; return; }
      if (!response.ok || !response.headers.get("Content-Type")?.includes("text/html")) throw new Error("Not an HTML page");
      const next = new DOMParser().parseFromString(await response.text(), "text/html");
      if (controller.signal.aborted) return;
      const runtime = [...next.scripts].find(s => s.getAttribute("src")?.includes("/_live/live.js"));
      if (!runtime || !loaded.has(new URL(runtime.getAttribute("src"), response.url).href)) { location.href = response.url; return; }
      for (const component of Live.all()) component.destroy();
      const scripts = [...next.querySelectorAll("script")].map(s => { const copy = s.cloneNode(true); s.remove(); return copy; });
      const destination = new URL(response.url);
      destination.hash = url.hash;
      pageId = pop ? history.state?.livePage ?? identify() : identify();
      history[pop ? "replaceState" : "pushState"]({ ...history.state, livePage: pageId }, "", destination);
      const replace = () => {
        window.Alpine?.destroyTree(document.body);
        for (const attr of [...document.documentElement.attributes]) document.documentElement.removeAttributeNode(attr);
        for (const attr of next.documentElement.attributes) document.documentElement.setAttributeNode(attr.cloneNode());
        for (const node of [...document.head.children]) if (node.tagName !== "SCRIPT") node.remove();
        document.head.append(...next.head.childNodes);
        document.body.replaceWith(next.body);
      };
      if (window.Alpine) Alpine.mutateDom(replace); else replace();
      Live.init(document.body);
      for (const original of scripts) {
        if (controller.signal.aborted) return;
        const src = original.getAttribute("src");
        const absolute = src && new URL(src, response.url).href;
        if (absolute && loaded.has(absolute)) continue;
        const script = document.createElement("script");
        for (const attr of original.attributes) script.setAttribute(attr.name, attr.value);
        script.textContent = original.textContent;
        if (absolute || script.type === "module") {
          if (absolute) script.src = absolute;
          script.async = false;
          await new Promise((resolve, reject) => { script.onload = resolve; script.onerror = reject; document.body.append(script); });
          if (absolute) loaded.add(absolute);
        } else document.body.append(script);
      }
      if (controller.signal.aborted) return;
      window.Alpine?.initTree(document.body);
      const target = url.hash && document.getElementById(decodeURIComponent(url.hash.slice(1)));
      const focus = target || document.querySelector("h1, main") || document.body;
      const tabIndex = focus.getAttribute("tabindex");
      if (tabIndex === null) focus.setAttribute("tabindex", "-1");
      focus.focus({ preventScroll: true });
      if (tabIndex === null) focus.removeAttribute("tabindex");
      if (target) target.scrollIntoView();
      else window.scrollTo(0, 0);
      document.dispatchEvent(new CustomEvent("live:navigated", { detail: { url: location.href } }));
    } catch (e) {
      if (!controller.signal.aborted) location.href = url.href;
    }
  }

  Live.navigate = href => navigate(href);
  document.addEventListener("click", event => {
    const link = event.target.closest?.("a[live\\:navigate]");
    if (!link || event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey
      || link.hasAttribute("download") || link.target && link.target !== "_self") return;
    const url = new URL(link.href);
    if (url.origin !== location.origin || url.pathname === location.pathname && url.search === location.search && url.hash) return;
    event.preventDefault();
    navigate(url.href);
  });
  window.addEventListener("popstate", event => {
    if (event.state?.livePage === pageId) {
      for (const component of Live.all()) component.restoreUrl();
    } else navigate(location.href, true);
  });
})();
