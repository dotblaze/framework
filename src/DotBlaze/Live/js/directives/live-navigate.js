export function listenForNavigation(navigate) {
  document.addEventListener("click", event => {
    const link = event.target.closest?.("a[live\\:navigate]");
    if (!link || event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey
      || link.hasAttribute("download") || link.target && link.target !== "_self") return;
    const url = new URL(link.href);
    if (url.origin !== location.origin || url.pathname === location.pathname && url.search === location.search && url.hash) return;
    event.preventDefault();
    navigate(url.href);
  });
}
