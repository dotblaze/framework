// Keep one native input for autofill, paste, validation and form/Live binding.
export function otp(input) {
  if (input.parentElement?.classList.contains('ui-otp-group')) return;
  const length = input.maxLength;
  if (length < 1 || length > 12) return;
  const group = document.createElement('span');
  group.className = 'ui-otp-group';
  group.style.setProperty('--otp-length', length);
  const slots = document.createElement('span');
  slots.className = 'ui-otp-slots';
  slots.setAttribute('aria-hidden', 'true');
  for (let i = 0; i < length; i++) slots.append(document.createElement('span'));
  input.before(group);
  group.append(input, slots);
  const sync = () => {
    [...slots.children].forEach((slot, i) => {
      slot.textContent = input.value[i] ?? '';
      slot.classList.toggle('ui-otp-active', document.activeElement === input && i === Math.min(input.selectionStart ?? 0, length - 1));
    });
    group.classList.toggle('ui-otp-disabled', input.disabled);
  };
  for (const type of ['input', 'change', 'focus', 'blur', 'keyup', 'select']) input.addEventListener(type, sync);
  input.addEventListener('click', event => {
    const rect = group.getBoundingClientRect();
    const index = Math.min(input.value.length, Math.max(0, Math.floor((event.clientX - rect.left) / (rect.width / length))));
    input.setSelectionRange(index, index);
    sync();
  });
  input.form?.addEventListener('reset', () => setTimeout(sync, 0));
  sync();
}
