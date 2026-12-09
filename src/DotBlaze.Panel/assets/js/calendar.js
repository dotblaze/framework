import { createCalendar, destroyCalendar, DayGrid, TimeGrid, List, ResourceTimeGrid, ResourceTimeline, Interaction } from '@event-calendar/core';
import '@event-calendar/core/index.css';
import '../css/calendar.css';

export function mountCalendar(root) {
    const config = JSON.parse(root.dataset.calendarOptions);
    const host = root.querySelector('[data-calendar-host]');
    const status = root.querySelector('[data-calendar-status]');
    const retry = root.querySelector('[data-calendar-retry]');
    const owner = root.closest('[live\\:id]');
    const controller = new AbortController();
    let calendar, range, generation = 0, destroyed = false, revision = root.dataset.calendarRevision;
    const pending = new Map();
    window.addEventListener('panel-calendar-response', event => {
        const resolve = pending.get(event.detail?.requestId);
        if (resolve) { pending.delete(event.detail.requestId); resolve(event.detail); }
    }, { signal: controller.signal });
    async function request(method, args) {
        const component = window.Live?.find(owner?.getAttribute('live:id'));
        if (!component) throw new Error('Calendar requires a Panel Live widget.');
        const id = crypto.randomUUID();
        let answer;
        pending.set(id, value => { answer = value; });
        try {
            await component.commit([{ method, params: [...args, id] }]);
            if (destroyed || !answer) throw new Error('Calendar request failed.');
            return answer;
        } finally { pending.delete(id); }
    }
    const error = message => { if (!destroyed) { status.textContent = message; retry.hidden = false; } };
    async function fetchEvents() {
        if (!range || destroyed) return;
        const version = ++generation;
        status.textContent = 'Loading events…'; retry.hidden = true;
        host.setAttribute('aria-busy', 'true');
        try {
            const data = await request('CalendarFetch', [range]);
            if (destroyed || version !== generation) return;
            calendar.setOption('resources', data.resources);
            calendar.setOption('events', data.events.map(event => ({ ...event, editable: config.editable && event.editable !== false })));
            status.textContent = data.events.length ? '' : 'No events in this range.';
        } catch {
            if (version === generation) {
                calendar?.setOption('events', []);
                error('Events could not be loaded. Retry to refresh the calendar.');
            }
        } finally { if (version === generation && !destroyed) host.removeAttribute('aria-busy'); }
    }
    // Keep browser-local wall clock values; do not turn all-day dates into UTC instants.
    function dateString(date, allDay) {
        const pad = n => String(n).padStart(2, '0');
        const day = `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
        return allDay ? day : `${day}T${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}`;
    }
    const selection = info => ({ start: dateString(info.start ?? info.date, info.allDay), end: info.end ? dateString(info.end, info.allDay) : null, allDay: info.allDay, resourceId: info.resource?.id == null ? null : String(info.resource.id) });
    async function interact(kind, payload, revert) {
        try {
            const result = await request('CalendarInteract', [kind, payload]);
            if (!result.accepted) {
                revert?.(); error('This change was not saved. Your previous event is unchanged.'); return;
            }
            await fetchEvents();
        } catch { revert?.(); error('The calendar action failed. Refresh events before trying again.'); }
    }
    const change = kind => info => interact('change', {
        id: String(info.event.id), start: dateString(info.event.start, info.event.allDay),
        end: info.event.end ? dateString(info.event.end, info.event.allDay) : null,
        allDay: info.event.allDay, resourceIds: (info.event.resourceIds ?? []).map(String), kind,
    }, info.revert);
    calendar = createCalendar(host, [DayGrid, TimeGrid, List, ResourceTimeGrid, ResourceTimeline, Interaction], {
        view: config.initialView, ...(config.date ? { date: config.date } : {}),
        locale: config.locale, firstDay: config.firstDay, timeZone: 'local',
        height: 'auto', editable: config.editable, selectable: config.selectable,
        headerToolbar: { start: 'prev,next today', center: 'title', end: config.views.join(',') },
        buttonText: { today: 'Today', dayGridMonth: 'Month', timeGridWeek: 'Week', timeGridDay: 'Day', listWeek: 'List', listDay: 'Day list', listMonth: 'Month list', resourceTimeGridDay: 'Resources', resourceTimeGridWeek: 'Resource week', resourceTimelineDay: 'Timeline day', resourceTimelineWeek: 'Timeline week', resourceTimelineMonth: 'Timeline month' },
        datesSet: info => {
            range = { start: info.startStr, end: info.endStr, view: info.view.type };
            // datesSet may run during construction, before calendar is assigned.
            queueMicrotask(fetchEvents);
        },
        eventClick: info => interact('eventClick', String(info.event.id)),
        dateClick: info => interact('dateClick', selection(info)),
        select: info => interact('select', selection(info)),
        eventDrop: change('drop'), eventResize: change('resize'),
        eventContent: info => {
            const text = document.createElement('span');
            text.textContent = [info.timeText, info.event.title].filter(Boolean).join(' ');
            return { domNodes: [text] };
        },
    });
    // Preserve the Panel's button typography, focus styles and active theme.
    const buttons = () => {
        for (const button of host.querySelectorAll('.ec-button')) {
            button.classList.add('fi-btn');
            if (button.classList.contains('ec-prev')) button.setAttribute('aria-label', 'Previous period');
            if (button.classList.contains('ec-next')) button.setAttribute('aria-label', 'Next period');
        }
    };
    buttons();
    const observer = new MutationObserver(buttons); observer.observe(host, { childList: true, subtree: true });
    retry.addEventListener('click', fetchEvents, { signal: controller.signal });
    return {
        sync() {
            if (root.dataset.calendarRevision !== revision) { revision = root.dataset.calendarRevision; fetchEvents(); }
        },
        destroy() { destroyed = true; generation++; controller.abort(); pending.clear(); observer.disconnect(); destroyCalendar(calendar); },
    };
}
