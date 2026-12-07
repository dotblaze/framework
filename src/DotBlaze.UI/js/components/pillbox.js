import { $, button, blocked, emit } from "./shared.js";

export function pills(root) {
  const input = $(root, 'select'), target = $(root, '[data-ui-pills]');
  target.replaceChildren();
  [...input.selectedOptions].forEach(option => {
    const chip = document.createElement('span'); chip.className = 'ui-pill';
    const text = document.createElement('span'); text.textContent = option.textContent; chip.append(text);
    const remove = button('×', () => { if (blocked(input)) return; option.selected = false; emit(input); pills(root); $(root, '[data-ui-pill-input]').focus(); });
    remove.setAttribute('aria-label', `Remove ${option.textContent}`); remove.disabled = blocked(input); chip.append(remove); target.append(chip);
  });
  $(root, '[data-ui-pill-input]').disabled = blocked(input); $(root, '[data-ui-pill-add]').disabled = blocked(input);
  // Keep the select in the form and Live state, but remove its duplicate visible UI after enhancement.
  input.hidden = true;
  $(root, '[data-ui-pill-input]').setAttribute('aria-label', input.labels?.[0]?.textContent || input.getAttribute('aria-label') || 'Add a tag');
}
export function addPill(root) {
  const select = $(root, 'select'), input = $(root, '[data-ui-pill-input]'), value = input.value.trim();
  if (!value || blocked(select)) return;
  let option = [...select.options].find(o => o.value === value);
  if (!option) { option = new Option(value, value); select.add(option); }
  if (option.disabled) return;
  option.selected = true; input.value = ''; emit(select); pills(root); input.focus();
}
