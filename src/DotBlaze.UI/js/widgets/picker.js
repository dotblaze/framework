import { states, all, blocked, destroy } from "./shared.js";

const formats = { date: 'Y-m-d', datetime: 'Y-m-d\\TH:i', time: 'H:i' };
export function picker(root) {
  if (!window.flatpickr) throw new Error('Date/time picker requires flatpickr.js');
  const input = root.querySelector('input'), host = root.querySelector('[data-ui-picker-host]'), kind = root.dataset.uiPicker;
  const signature = JSON.stringify([input.min, input.max, input.disabled, input.readOnly, root.dataset.inline, root.dataset.minuteStep]);
  let state = states.get(root);
  if (state && (state.input !== input || state.signature !== signature)) { destroy(root); state = null; }
  if (!state) {
    const originalReadonly = input.readOnly;
    const fp = flatpickr(input, {
      disableMobile: true, allowInput: true, dateFormat: formats[kind] || formats.date,
      enableTime: kind !== 'date', noCalendar: kind === 'time', time_24hr: true,
      minuteIncrement: Math.max(1, Math.min(60, Number(root.dataset.minuteStep) || 1)),
      inline: root.hasAttribute('data-inline'), appendTo: host,
      position: instance => {
        if (instance.config.inline) return;
        // Flatpickr's default uses document coordinates, but our host is inside a positioned root.
        const calendar = instance.calendarContainer, field = input.getBoundingClientRect(), parent = root.getBoundingClientRect();
        const above = window.innerHeight - field.bottom < calendar.offsetHeight + 2 && field.top >= calendar.offsetHeight + 2;
        const left = Math.max(0, Math.min(field.left, document.documentElement.clientWidth - calendar.offsetWidth));
        calendar.classList.toggle('arrowTop', !above);
        calendar.classList.toggle('arrowBottom', above);
        calendar.style.top = `${(above ? field.top - calendar.offsetHeight - 2 : field.bottom + 2) - parent.top - root.clientTop + root.scrollTop}px`;
        calendar.style.left = `${left - parent.left - root.clientLeft + root.scrollLeft}px`;
        calendar.style.right = 'auto';
      },
      minDate: kind !== 'time' ? input.min || undefined : undefined,
      maxDate: kind !== 'time' ? input.max || undefined : undefined,
      minTime: kind === 'time' ? input.min || undefined : undefined,
      maxTime: kind === 'time' ? input.max || undefined : undefined,
      clickOpens: !blocked(input),
      onChange: () => { if (states.has(root)) states.get(root).value = input.value; },
      onOpen: (_, __, instance) => { if (input.disabled || originalReadonly) instance.close(); },
    });
    input.readOnly = originalReadonly;
    const container = fp.calendarContainer;
    container.setAttribute('aria-label', input.labels?.[0]?.textContent || input.getAttribute('aria-label') || 'Choose date and time');
    if (!root.hasAttribute('data-inline')) container.setAttribute('role', 'dialog');
    all(container, '.flatpickr-prev-month,.flatpickr-next-month').forEach((el, i) => {
      el.tabIndex = 0; el.setAttribute('role', 'button'); el.setAttribute('aria-label', i ? 'Next month' : 'Previous month');
      el.addEventListener('keydown', event => { if (['Enter',' '].includes(event.key)) { event.preventDefault(); el.click(); } });
    });
    const close = event => { if (event.key === 'Escape') { fp.close(); input.focus(); } };
    container.addEventListener('keydown', close);
    state = { kind: 'picker', input, fp, signature, value: input.value, cleanup: () => { container.removeEventListener('keydown', close); fp.destroy(); input.readOnly = originalReadonly; } };
    states.set(root, state);
  }
  if (input.value !== state.value) { state.fp.setDate(input.value, false); state.value = input.value; }
  root.classList.toggle('ui-widget-disabled', blocked(input));
  if (root.hasAttribute('data-inline')) state.fp.calendarContainer.inert = blocked(input);
}
