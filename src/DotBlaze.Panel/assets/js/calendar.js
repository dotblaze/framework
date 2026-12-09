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
    // CSS icons leave the library-owned button contents intact across view changes.
    // Simple 24px outline symbols keep each view legible at toolbar size.
    const frame = 'M5 3h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2';
    const list = 'M8 6h13 M8 12h13 M8 18h13 M3 6h.01 M3 12h.01 M3 18h.01';
    const resources = 'M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2 M13 7a4 4 0 1 1-8 0 4 4 0 0 1 8 0 M22 21v-2a4 4 0 0 0-3-3.87 M16 3.13a4 4 0 0 1 0 7.75';
    const timeline = 'M4 6h10 M10 12h10 M4 18h7';
    const icons = {
        prev: ['Previous period', 'm15 18-6-6 6-6'],
        next: ['Next period', 'm9 6 6 6-6 6'],
        today: ['Today', 'M5 4h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2 M8 2v4 M16 2v4 M3 10h18 M13.5 16a1.5 1.5 0 1 1-3 0 1.5 1.5 0 0 1 3 0'],
        dayGridMonth: ['Month', 'M3 3h7v7H3z M14 3h7v7h-7z M3 14h7v7H3z M14 14h7v7h-7z'],
        timeGridWeek: ['Week', frame + ' M9 3v18 M15 3v18'],
        timeGridDay: ['Day', frame + ' M3 9h18'],
        listWeek: ['List', list],
        listDay: ['Day list', list],
        listMonth: ['Month list', list],
        resourceTimeGridDay: ['Resources', resources],
        resourceTimeGridWeek: ['Resource week', resources],
        resourceTimelineDay: ['Timeline day', timeline],
        resourceTimelineWeek: ['Timeline week', timeline],
        resourceTimelineMonth: ['Timeline month', timeline],
    };
    const buttons = () => {
        for (const button of host.querySelectorAll('.ec-button')) {
            button.classList.add('fi-btn');
            const key = Object.keys(icons).find(key => button.classList.contains('ec-' + key));
            if (!key) continue;
            const [label, path] = icons[key];
            button.setAttribute('aria-label', label); button.title = label;
            button.classList.add('db-calendar-icon-button');
            const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" fill="none" stroke="black" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round"><path d="${path}"/></svg>`;
            button.style.setProperty('--db-calendar-icon', `url("data:image/svg+xml,${encodeURIComponent(svg)}")`);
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
