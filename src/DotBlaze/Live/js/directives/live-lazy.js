export function observeLazy(component, el) {
  if (el.hasAttribute("live:lazy")) {
    component.observer = new IntersectionObserver(entries => {
      if (!entries.some(e => e.isIntersecting)) return;
      component.observer.disconnect();
      el.removeAttribute("live:lazy");
      component.commit([{ method: "__lazyLoad" }]);
    });
    component.observer.observe(el);
  }
}
