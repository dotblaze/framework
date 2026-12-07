// DotBlaze UI combobox: progressively enhances <x-ui.combobox> (a native <select> inside [data-ui-combobox])
// into a searchable single or multiple select. No dependencies. The native select stays the source of truth:
// forms, live:model, and server-rendered `selected` keep working, and without this script the select is used as is.
(() => {
  if (window.DotBlazeCombobox) return;
  let uid = 0;
  const instances = new Map();
  const fold = text => text.normalize("NFD").replace(/[̀-ͯ]/g, "").toLowerCase().trim();
  const create = (tag, className, attributes = {}) => {
    const el = document.createElement(tag);
    if (className) el.className = className.trim();
    for (const [name, value] of Object.entries(attributes)) el.setAttribute(name, value);
    return el;
  };
  // Live morphs remove attributes it did not render; only write when different so observers do not loop.
  const attr = (el, name, value) => {
    if (value === null || value === undefined || value === false) { if (el.hasAttribute(name)) el.removeAttribute(name); }
    else if (el.getAttribute(name) !== String(value)) el.setAttribute(name, value);
  };

  class Combobox {
    constructor(root) {
      this.root = root;
      this.select = root.querySelector(":scope > select");
      this.ui = root.querySelector(":scope > .ui-combobox-ui");
      this.multiple = this.select.multiple;
      this.key = this.select.id || `ui-combobox-${++uid}`;
      this.expanded = false;
      this.items = [];
      this.active = -1;
      this.build();
      this.sync();
      this.observer = new MutationObserver(() => this.sync());
      this.observer.observe(this.select, { childList: true, subtree: true, attributes: true, characterData: true });
      root.classList.add("ui-combobox-ready");
    }

    build() {
      const listId = `${this.key}-listbox`;
      // Caller classes for the generated parts (control-class, listbox-class, option-class, chip-class attributes).
      const extra = name => this.root.dataset[name] ? " " + this.root.dataset[name] : "";
      this.classes = { option: "ui-combobox-option" + extra("optionClass"), chip: "ui-combobox-chip" + extra("chipClass") };
      this.control = create("div", "ui-control ui-combobox-control" + extra("controlClass"));
      this.input = create("input", "ui-combobox-input", {
        type: "text", id: `${this.key}-search`, role: "combobox", autocomplete: "off", spellcheck: "false",
        "aria-autocomplete": "list", "aria-expanded": "false", "aria-controls": listId,
      });
      this.listbox = create("ul", "ui-combobox-listbox" + extra("listboxClass"), { id: listId, role: "listbox", tabindex: "-1" });
      if (this.multiple) this.listbox.setAttribute("aria-multiselectable", "true");
      this.listbox.hidden = true;
      this.status = create("span", "ui-combobox-status", { role: "status" });
      if (this.multiple) { this.chips = create("span", "ui-combobox-chips"); this.control.append(this.chips); }
      this.control.append(this.input);
      this.ui.replaceChildren(this.control, this.listbox, this.status);

      this.input.addEventListener("input", () => { this.typed = true; this.show(); this.render(true); });
      this.input.addEventListener("keydown", event => this.keydown(event));
      this.input.addEventListener("blur", () => this.hide());
      this.control.addEventListener("mousedown", event => {
        if (this.input.disabled) return;
        const remove = event.target.closest(".ui-combobox-chip-remove");
        if (event.target !== this.input) event.preventDefault();
        if (remove) { this.toggle(this.select.options[Number(remove.dataset.index)], false); return; }
        this.input.focus();
        this.expanded && event.target !== this.input ? this.hide() : this.show();
      });
      this.listbox.addEventListener("mousedown", event => event.preventDefault());
      this.listbox.addEventListener("click", event => {
        const li = event.target.closest("[role=option]");
        if (li) this.choose(this.items.findIndex(item => item.li === li));
      });
      this.listbox.addEventListener("mousemove", event => {
        const li = event.target.closest("[role=option]");
        const index = this.items.findIndex(item => item.li === li);
        if (index >= 0 && index !== this.active) this.highlight(index, false);
      });
      // Labels point at the native select; send focus (label clicks, validation) to the search input.
      this.select.addEventListener("focus", () => this.input.focus());
      this.select.addEventListener("invalid", () => this.input.focus());
    }

    placeholder() {
      const empty = [...this.select.options].find(option => option.value === "");
      return this.root.dataset.placeholder || (!this.multiple && empty ? empty.text : "");
    }

    // Mirror the native select (selection, labels, state) into the enhanced UI.
    sync() {
      const select = this.select, input = this.input;
      attr(select, "tabindex", "-1");
      attr(select, "aria-hidden", "true");
      // Never add ids to server-rendered labels: Live morphs match elements by id and would rebuild the field.
      const labels = [...select.labels];
      const labelled = labels.length > 0 && labels.every(label => label.id);
      attr(input, "aria-labelledby", labelled ? labels.map(label => label.id).join(" ") : null);
      attr(input, "aria-label", labelled ? null : labels.map(label => label.textContent.trim()).join(" ") || select.getAttribute("aria-label"));
      attr(input, "aria-describedby", select.getAttribute("aria-describedby"));
      attr(input, "aria-invalid", select.getAttribute("aria-invalid"));
      attr(input, "aria-required", select.required ? "true" : null);
      input.disabled = select.disabled;
      this.control.classList.toggle("ui-combobox-disabled", select.disabled);
      this.control.toggleAttribute("aria-invalid", select.getAttribute("aria-invalid") === "true");
      if (select.disabled && this.expanded) this.hide();

      const selected = [...select.selectedOptions].filter(option => option.value !== "" || !this.multiple);
      if (this.multiple) {
        this.chips.replaceChildren(...selected.map(option => {
          const chip = create("span", this.classes.chip);
          chip.append(create("span", "ui-combobox-chip-label"));
          chip.firstChild.textContent = option.text;
          if (!select.disabled) {
            const remove = create("button", "ui-combobox-chip-remove", { type: "button", tabindex: "-1", "aria-label": `Remove ${option.text}`, "data-index": option.index });
            chip.append(remove);
          }
          return chip;
        }));
        input.placeholder = selected.length ? "" : this.placeholder();
      } else {
        // Closed: show the selected label. Open: search from an empty input, with the current label as a hint.
        const label = selected[0] && selected[0].value !== "" ? selected[0].text : "";
        if (!this.expanded) { input.value = label; input.placeholder = this.placeholder(); }
        else { if (!this.typed) input.value = ""; input.placeholder = label || this.placeholder(); }
      }
      if (this.expanded) this.render(false);
    }

    // Build the option list from the native select, filtered by what the user typed.
    render(fromTyping) {
      const query = this.typed ? fold(this.input.value) : "";
      const previous = this.items[this.active]?.option;
      this.items = [];
      const nodes = [];
      const add = (option, group) => {
        if (option.hidden || (this.multiple && option.value === "")) return;
        if (query && !fold(option.text).includes(query)) return;
        if (group && group.pending) { nodes.push(group.pending); group.pending = null; }
        const li = create("li", this.classes.option, { role: "option", id: `${this.listbox.id}-${option.index}`, "aria-selected": String(option.selected) });
        if (option.disabled || group?.disabled) li.setAttribute("aria-disabled", "true");
        li.textContent = option.text;
        this.items.push({ option, li });
        nodes.push(li);
      };
      for (const child of this.select.children) {
        if (child.tagName === "OPTION") add(child, null);
        else if (child.tagName === "OPTGROUP") {
          const header = create("li", "ui-combobox-group", { role: "presentation" });
          header.textContent = child.label;
          const group = { pending: header, disabled: child.disabled };
          for (const option of child.children) if (option.tagName === "OPTION") add(option, group);
        }
      }
      const empty = this.root.dataset.empty || "No results";
      if (!this.items.length) {
        const li = create("li", "ui-combobox-empty", { role: "presentation" });
        li.textContent = empty;
        nodes.push(li);
      }
      this.listbox.replaceChildren(...nodes);
      this.status.textContent = this.items.length ? "" : empty;
      // Keep the highlighted option across re-renders; on open start at the current value; after typing, the first match.
      let index = fromTyping ? -1 : this.items.findIndex(item => item.option === previous);
      if (!this.enabled(index) && !this.typed) index = this.items.findIndex((item, i) => item.option.selected && this.enabled(i));
      if (!this.enabled(index)) index = this.items.findIndex((_, i) => this.enabled(i));
      this.highlight(index, true);
    }

    enabled(index) {
      return index >= 0 && index < this.items.length && !this.items[index].li.hasAttribute("aria-disabled");
    }

    highlight(index, scroll) {
      this.items[this.active]?.li.removeAttribute("data-active");
      this.active = index;
      const item = this.items[index];
      if (!item) { this.input.removeAttribute("aria-activedescendant"); return; }
      item.li.setAttribute("data-active", "");
      this.input.setAttribute("aria-activedescendant", item.li.id);
      if (scroll) item.li.scrollIntoView({ block: "nearest" });
    }

    move(step) {
      const indexes = [...this.items.keys()];
      if (step === "first" || step === "last") {
        const index = (step === "first" ? indexes : indexes.reverse()).find(i => this.enabled(i));
        if (index !== undefined) this.highlight(index, true);
        return;
      }
      for (let i = this.active + step; i >= 0 && i < this.items.length; i += step)
        if (this.enabled(i)) return this.highlight(i, true);
    }

    show() {
      if (this.expanded || this.select.disabled) return;
      this.expanded = true;
      this.items = [];
      this.active = -1;
      this.input.setAttribute("aria-expanded", "true");
      this.listbox.hidden = false;
      this.root.classList.add("ui-combobox-open");
      this.sync();
    }

    hide() {
      if (!this.expanded) return;
      this.expanded = false;
      this.typed = false;
      this.input.setAttribute("aria-expanded", "false");
      this.input.removeAttribute("aria-activedescendant");
      this.listbox.hidden = true;
      this.root.classList.remove("ui-combobox-open");
      this.status.textContent = "";
      if (this.multiple) this.input.value = "";
      this.sync();
    }

    choose(index) {
      const item = this.items[index];
      if (!item || item.li.hasAttribute("aria-disabled")) return;
      if (this.multiple) {
        this.highlight(index, false);
        this.toggle(item.option, !item.option.selected);
        if (this.typed) { this.input.value = ""; this.typed = false; this.render(false); }
      } else {
        const changed = !item.option.selected;
        item.option.selected = true;
        this.hide();
        if (changed) this.emit();
      }
    }

    toggle(option, selected) {
      if (!option || option.selected === selected) return;
      option.selected = selected;
      this.emit();
      this.sync();
    }

    emit() {
      this.select.dispatchEvent(new Event("input", { bubbles: true }));
      this.select.dispatchEvent(new Event("change", { bubbles: true }));
    }

    keydown(event) {
      switch (event.key) {
        case "ArrowDown":
          event.preventDefault();
          if (!this.expanded) this.show(); else this.move(1);
          break;
        case "ArrowUp":
          event.preventDefault();
          if (!this.expanded) this.show(); else this.move(-1);
          break;
        case "Home": case "End":
          if (!this.expanded) return;
          event.preventDefault();
          this.move(event.key === "Home" ? "first" : "last");
          break;
        case "Enter":
          if (!this.expanded) return;
          event.preventDefault();
          this.choose(this.active);
          break;
        case "Escape":
          if (!this.expanded) return;
          event.preventDefault();
          event.stopPropagation();
          this.hide();
          break;
        case "Tab":
          this.hide();
          break;
        case "Backspace":
          if (this.multiple && this.input.value === "") {
            const last = [...this.select.selectedOptions].filter(option => option.value !== "").pop();
            if (last) { event.preventDefault(); this.toggle(last, false); }
          }
          break;
      }
    }

    destroy() {
      this.observer.disconnect();
      instances.delete(this.root);
    }
  }

  function enhance(scope = document) {
    const roots = [];
    if (scope.matches?.("[data-ui-combobox]")) roots.push(scope);
    roots.push(...(scope.querySelectorAll?.("[data-ui-combobox]") ?? []));
    for (const root of roots) {
      const existing = instances.get(root);
      if (existing && root.querySelector(":scope > .ui-combobox-ui")?.contains(existing.input)) { existing.sync(); continue; }
      if (!root.querySelector(":scope > select") || !root.querySelector(":scope > .ui-combobox-ui")) continue;
      existing?.destroy();
      instances.set(root, new Combobox(root));
    }
  }

  function start() {
    enhance();
    // A label click would focus and "click" the hidden select (opening the native picker); focus the search instead.
    document.addEventListener("click", event => {
      const label = event.target.closest?.("label");
      const instance = label?.control && instances.get(label.control.parentElement);
      if (!instance || instance.root.contains(event.target)) return;
      event.preventDefault();
      instance.input.focus();
    }, true);
    // Pick up comboboxes added later (Live navigation, lazy components, teleports) and drop removed ones.
    new MutationObserver(records => {
      for (const record of records) for (const node of record.addedNodes) if (node.nodeType === 1) enhance(node);
      for (const [root, instance] of instances) if (!root.isConnected) instance.destroy();
    }).observe(document.documentElement, { childList: true, subtree: true });
    // Live writes model values into the select after rendering without DOM mutations; re-sync afterwards.
    if (window.Live?.hook) {
      window.Live.hook("component.init", ({ component }) => enhance(component.el));
      window.Live.hook("morph.updated", ({ el }) => enhance(el));
    }
  }

  window.DotBlazeCombobox = { enhance };
  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", start, { once: true });
  else start();
})();
