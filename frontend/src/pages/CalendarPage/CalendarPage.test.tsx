import { act, screen, waitFor, fireEvent, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, it, expect, vi } from 'vitest';
import { http, HttpResponse } from 'msw';
import CalendarPage from './CalendarPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { setSession } from '../../test/helpers/session';

// Сценарии проходят форму целиком (много ввода): под параллельной нагрузкой 5 с по умолчанию не хватает
vi.setConfig({ testTimeout: 20_000 });

// Сроки работ — отдельный запрос календаря (С11); тесты событий получают пустой список сроков
beforeEach(() => server.use(http.get(`${API}/public/calendar/deadlines`, () => HttpResponse.json([]))));

function usePhone() {
    vi.stubGlobal('matchMedia', vi.fn(() => ({
        matches: true,
        addEventListener: vi.fn(),
        removeEventListener: vi.fn(),
    })));
}

it('phone shows stacked months and opens the selected day with events in time order', async () => {
    usePhone();
    setSession('student');
    const date = new Date();
    date.setHours(10, 30, 0, 0);
    const later = new Date(date);
    later.setHours(14, 0);
    server.use(http.get(`${API}/public/calendar/events`, () => HttpResponse.json([
        { id: 'later', title: 'Вебинар', eventType: 1, userId: 'other', startsAtUtc: later.toISOString(), endsAtUtc: later.toISOString() },
        { id: 'first', title: 'Лекция по сетям', eventType: 0, userId: 'other', startsAtUtc: date.toISOString(), endsAtUtc: later.toISOString() },
    ])));
    const { container } = renderPage(<CalendarPage />);
    await waitFor(() => expect(container.querySelector('.mobile-calendar__scheduled')).toBeInTheDocument());
    expect(container.querySelectorAll('.rdp-month')).toHaveLength(3);
    expect(container.querySelector('.cal-card')).not.toBeInTheDocument();
    const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: /есть события/ }));
    expect(screen.getByRole('list', { name: 'Расписание по часам' })).toBeInTheDocument();
    expect(screen.getAllByRole('article').map(element => element.textContent)).toEqual([
        expect.stringContaining('Лекция по сетям'), expect.stringContaining('Вебинар'),
    ]);
    expect(screen.queryByRole('button', { name: /Создать событие в/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Удалить/ })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Следующий день' }));
    expect(screen.getByText('На этот день событий нет')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: /К месяцам/ }));
    await user.click(screen.getByRole('button', { name: 'Показать следующие месяцы' }));
    expect(container.querySelectorAll('.rdp-month')).toHaveLength(6);
});

it('phone teacher creates an event for the selected hour through the existing API', async () => {
    usePhone();
    setSession('teacher');
    let body: unknown;
    let events: object[] = [];
    let deleted = 0;
    server.use(
        http.get(`${API}/public/calendar/events`, () => HttpResponse.json(events)),
        http.post(`${API}/public/calendar/event`, async ({ request }) => {
            body = await request.json();
            events = [{ ...(body as object), id: 'mobile-event', userId: 'user-1' }];
            return HttpResponse.json(events[0]);
        }),
        http.delete(`${API}/public/calendar/event/mobile-event`, () => {
            deleted++;
            return new HttpResponse(null, { status: 204 });
        }),
    );
    renderPage(<CalendarPage />);
    await waitFor(() => expect(screen.queryByText('Загружаем события…')).not.toBeInTheDocument());
    const user = userEvent.setup();
    const target = new Date(new Date().getFullYear(), new Date().getMonth() + 1, 12);
    const label = target.toLocaleDateString('ru-RU', { day: 'numeric', month: 'long', year: 'numeric' });
    await user.click(screen.getByRole('button', { name: label }));
    await user.click(screen.getByRole('button', { name: 'Создать событие в 14:00' }));
    target.setHours(14, 0, 0, 0);
    const pad = (n: number) => String(n).padStart(2, '0');
    expect(screen.getByRole('textbox', { name: 'Начало *' })).toHaveValue(`${pad(target.getDate())}.${pad(target.getMonth() + 1)}.${target.getFullYear()}, 14:00`);
    await user.type(screen.getByPlaceholderText('Введите название'), 'Мобильное событие');
    await user.click(screen.getByRole('button', { name: 'Создать' }));
    expect(await screen.findByText('Мобильное событие')).toBeInTheDocument();
    expect(body).toMatchObject({ title: 'Мобильное событие', startsAtUtc: target.toISOString() });
    await user.click(screen.getByRole('button', { name: 'Удалить Мобильное событие' }));
    await user.click(within(screen.getByRole('alertdialog', { name: 'Удалить событие?' })).getByRole('button', { name: 'Удалить' }));
    await waitFor(() => expect(screen.queryByText('Мобильное событие')).not.toBeInTheDocument());
    expect(deleted).toBe(1);
});
it('student can view events but cannot create or delete them', async () => {
    setSession(); const now = new Date().toISOString();
    server.use(http.get(`${API}/public/calendar/events`, () => HttpResponse.json([{ id: 'e1', userId: 'other', title: 'Экзамен по сетям', eventType: 2, startsAtUtc: now, endsAtUtc: now }])));
    renderPage(<CalendarPage />); expect(await screen.findByText(/Экзамен по сетям/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Добавить/ })).not.toBeInTheDocument(); expect(screen.queryByTitle('Удалить')).not.toBeInTheDocument();
});
it('teacher creates an event with UTC dates and deletes their own event', async () => {
    setSession('teacher'); let body: unknown; let events: object[] = []; let deleted = 0;
    server.use(http.get(`${API}/public/calendar/events`, () => HttpResponse.json(events)),
        http.post(`${API}/public/calendar/event`, async ({ request }) => {
            body = await request.json(); events = [{ ...(body as object), id: 'e1', userId: 'user-1' }]; return new HttpResponse(null, { status: 201 });
        }), http.delete(`${API}/public/calendar/event/e1`, () => { deleted++; return new HttpResponse(null, { status: 204 }); }));
    renderPage(<CalendarPage />); const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: /Добавить/ }));
    await user.type(screen.getByPlaceholderText('Введите название'), 'Практика');
    const date = new Date(); const pad = (n: number) => String(n).padStart(2, '0');
    const local = `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
    const shown = `${pad(date.getDate())}.${pad(date.getMonth() + 1)}.${date.getFullYear()}`;
    fireEvent.change(screen.getByRole('textbox', { name: 'Начало *' }), { target: { value: `${shown}, 10:00` } });
    fireEvent.change(screen.getByRole('textbox', { name: 'Конец *' }), { target: { value: `${shown}, 11:00` } });
    // Тип события — общий выпадающий список
    await user.click(screen.getByRole('combobox', { name: 'Тип события Лекция' }));
    await user.click(screen.getByRole('option', { name: 'Экзамен' }));
    await user.click(screen.getByRole('button', { name: 'Создать' }));
    expect(await screen.findByText(/Практика/)).toBeInTheDocument();
    expect(body).toMatchObject({ title: 'Практика', eventType: 2, startsAtUtc: new Date(`${local}T10:00`).toISOString(), endsAtUtc: new Date(`${local}T11:00`).toISOString() });
    expect(body).not.toHaveProperty('notifyAtUtc');
    await user.click(screen.getByTitle('Удалить'));
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Удалить' }));
    await waitFor(() => expect(screen.queryByText(/Практика/)).not.toBeInTheDocument()); expect(deleted).toBe(1);
});

it('desktop navigates library months without refetching and places events on their local start date', async () => {
    setSession();
    const now = new Date();
    const start = new Date(now.getFullYear(), now.getMonth() + 1, 12, 23, 30);
    const end = new Date(now.getFullYear(), now.getMonth() + 1, 14, 1);
    let requests = 0;
    server.use(http.get(`${API}/public/calendar/events`, () => {
        requests++;
        return HttpResponse.json([{ id: 'next', userId: 'other', title: 'Ночная лабораторная', eventType: 3, startsAtUtc: start.toISOString(), endsAtUtc: end.toISOString() }]);
    }));
    const { container } = renderPage(<CalendarPage />);
    await waitFor(() => expect(container.querySelector('[aria-busy=true]')).not.toBeInTheDocument());
    expect(screen.getAllByRole('gridcell')).toHaveLength(42);
    expect(container.querySelector('thead th')).toHaveTextContent('пн');
    expect(screen.queryByText(/Ночная лабораторная/)).not.toBeInTheDocument();
    const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: 'Следующий месяц' }));
    const cell = screen.getByText(/Ночная лабораторная/).closest('td')!;
    expect(cell.querySelector('.cal-day__num')).toHaveTextContent('12');
    expect(within(cell).getByText(/23:30 Ночная лабораторная/)).toBeInTheDocument();
    expect(container.querySelector('.cal-event')).toHaveStyle({ borderLeftColor: '#f97316' });
    expect(screen.getAllByText(/Ночная лабораторная/)).toHaveLength(1);
    await user.click(screen.getByRole('button', { name: 'Предыдущий месяц' }));
    expect(screen.queryByText(/Ночная лабораторная/)).not.toBeInTheDocument();
    expect(requests).toBe(1);
});

it.each(['teacher', 'admin'] as const)('desktop keeps deletion permissions for %s', async role => {
    setSession(role);
    const start = new Date().toISOString();
    server.use(http.get(`${API}/public/calendar/events`, () => HttpResponse.json([
        { id: 'own', userId: 'user-1', title: 'Своя лекция', eventType: 0, startsAtUtc: start, endsAtUtc: start },
        { id: 'other', userId: 'other-user', title: 'Чужая лекция', eventType: 0, startsAtUtc: start, endsAtUtc: start },
    ])));
    renderPage(<CalendarPage />);
    expect(await screen.findByRole('button', { name: 'Удалить Своя лекция' })).toBeInTheDocument();
    expect(Boolean(screen.queryByRole('button', { name: 'Удалить Чужая лекция' }))).toBe(role === 'admin');
});

it('explains a failed schedule load above the calendar and retries it', async () => {
    setSession(); let calls = 0; const now = new Date().toISOString();
    server.use(http.get(`${API}/public/calendar/events`, () => {
        calls += 1;
        return calls === 1
            ? HttpResponse.json({ code: 'server.internal_error', traceId: 'trace-cal' }, { status: 500 })
            : HttpResponse.json([{ id: 'e1', userId: 'other', title: 'Лекция', eventType: 0, startsAtUtc: now, endsAtUtc: now }]);
    }));
    const { container } = renderPage(<CalendarPage />);
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Не удалось загрузить расписание');
    expect(alert).toHaveTextContent('trace-cal');
    // Сетка месяца остаётся на месте — ошибка не убирает календарь
    expect(container.querySelectorAll('.cal-day')).toHaveLength(42);
    await userEvent.setup().click(within(alert).getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByText(/Лекция/, { selector: '.cal-event__text' })).toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
});

it('phone keeps the month grid in place while loading and shows a day skeleton instead of text', async () => {
    usePhone(); setSession('teacher');
    let release!: () => void; const gate = new Promise<void>(resolve => { release = resolve; });
    server.use(http.get(`${API}/public/calendar/events`, async () => { await gate; return HttpResponse.json([]); }));
    const { container } = renderPage(<CalendarPage />);
    expect(container.querySelector('.mobile-calendar')).toHaveAttribute('aria-busy', 'true');
    // Статус загрузки не вставляет строку над месяцами
    expect(screen.getByText('Загрузка расписания', { selector: 'p[role="status"]' })).toHaveClass('skeleton-sr-only');
    expect(container.querySelectorAll('.rdp-month')).toHaveLength(3);
    await userEvent.setup().click(screen.getAllByRole('button', { name: /\d{4}/ })[10]);
    const daySkeleton = screen.getByRole('status', { name: 'Загрузка расписания' });
    expect(daySkeleton).toHaveAttribute('aria-busy', 'true');
    expect(daySkeleton.querySelectorAll('.mobile-calendar__hour')).toHaveLength(24);
    expect(screen.queryByText('Загружаем расписание…')).not.toBeInTheDocument();
    await act(async () => release());
    expect(await screen.findByText('На этот день событий нет')).toBeInTheDocument();
    expect(screen.queryByRole('status')).not.toBeInTheDocument();
    expect(container.querySelector('[aria-busy="true"]')).not.toBeInTheDocument();
});

it('puts deadlines of the works into the month as links, shows the nearest one and filters "only deadlines" in the address', async () => {
    setSession('admin');
    const now = new Date();
    const soon = new Date(now.getFullYear(), now.getMonth(), now.getDate(), 23, 59);
    soon.setDate(soon.getDate() + (soon.getDate() > 25 ? 0 : 2));
    const lecture = new Date(soon); lecture.setHours(10, 0);
    server.use(
        http.get(`${API}/public/calendar/events`, () => HttpResponse.json([
            { id: 'e1', userId: 'other', title: 'Лекция: XSS', eventType: 0, startsAtUtc: lecture.toISOString(), endsAtUtc: lecture.toISOString() },
        ])),
        http.get(`${API}/public/calendar/deadlines`, () => HttpResponse.json([
            { laboratoryId: 'lab-x', title: 'XSS Workshop', block: 'Веб', deadlineAtUtc: soon.toISOString() },
        ])));
    const { container } = renderPage(<CalendarPage />, '/calendar', '/calendar');
    const link = await screen.findByRole('link', { name: 'Срок: XSS Workshop' });
    expect(link).toHaveAttribute('href', '/labs/lab-x');
    expect(container.querySelector('.cal-event--deadline')).toHaveStyle({ borderLeftColor: '#FACC15' });
    // Срок нельзя удалить даже администратору: это не событие, а срок работы
    expect(screen.queryByRole('button', { name: 'Удалить XSS Workshop' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Удалить Лекция: XSS' })).toBeInTheDocument();
    const nearest = screen.getByRole('region', { name: 'Ближайший срок' });
    expect(nearest).toHaveTextContent('XSS Workshop');
    expect(within(nearest).getByRole('link', { name: 'Открыть работу' })).toHaveAttribute('href', '/labs/lab-x');

    const user = userEvent.setup();
    const filter = screen.getByRole('button', { name: 'Только сроки' });
    await user.click(filter);
    expect(filter).toHaveAttribute('aria-pressed', 'true');
    expect(screen.queryByText(/Лекция: XSS/)).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Срок: XSS Workshop' })).toBeInTheDocument();
    await user.click(filter);
    expect(await screen.findByText(/Лекция: XSS/)).toBeInTheDocument();
});

it('keeps the events when deadlines fail and retries only the deadlines', async () => {
    setSession('student');
    let deadlineCalls = 0;
    server.use(
        http.get(`${API}/public/calendar/events`, () => HttpResponse.json([])),
        http.get(`${API}/public/calendar/deadlines`, () => ++deadlineCalls === 1
            ? HttpResponse.json({ code: 'server.internal_error', message: 'Внутренняя ошибка сервера', traceId: 'td' }, { status: 500 })
            : HttpResponse.json([])));
    renderPage(<CalendarPage />);
    expect(await screen.findByText('Сроки работ не загрузились. События календаря видны, сроки появятся после повтора.')).toBeInTheDocument();
    await userEvent.setup().click(screen.getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByText('Ближайших сроков нет')).toBeInTheDocument();
    expect(deadlineCalls).toBe(2);
});

it('marks busy days in the month grid and lists the full day under the grid for a narrow window', async () => {
    setSession('teacher');
    const day = new Date(); day.setHours(16, 0, 0, 0);
    const deadline = new Date(day); deadline.setHours(23, 59);
    server.use(
        http.get(`${API}/public/calendar/events`, () => HttpResponse.json([
            { id: 'own', userId: 'user-1', title: 'Длинная лекция про сетевую безопасность', eventType: 0, startsAtUtc: day.toISOString(), endsAtUtc: day.toISOString() },
        ])),
        http.get(`${API}/public/calendar/deadlines`, () => HttpResponse.json([
            { laboratoryId: 'lab-x', title: 'XSS Workshop', block: 'Веб', deadlineAtUtc: deadline.toISOString() },
        ])));
    renderPage(<CalendarPage />);
    const marker = await screen.findByRole('button', { name: /: 2 события, показать список$/ });
    // Полные подписи — в подсказке маркера, по порядку времени
    expect(marker).toHaveAttribute('title', '16:00 Длинная лекция про сетевую безопасность\nСрок: XSS Workshop');
    expect(marker.querySelectorAll('.cal-day__dot')).toHaveLength(2);
    const user = userEvent.setup();
    await user.click(marker);
    const list = screen.getByRole('list', { name: /^События / });
    expect(within(list).getAllByRole('listitem').map(item => item.textContent)).toEqual([
        expect.stringContaining('Длинная лекция про сетевую безопасность'), expect.stringContaining('Срок: XSS Workshop'),
    ]);
    expect(within(list).getByRole('link', { name: 'Срок: XSS Workshop' })).toHaveAttribute('href', '/labs/lab-x');
    expect(within(list).getByRole('button', { name: 'Удалить Длинная лекция про сетевую безопасность' })).toBeInTheDocument();
    expect(screen.getByRole('heading', { level: 3 })).toHaveFocus();
    await user.click(screen.getByRole('button', { name: 'Закрыть список дня' }));
    expect(screen.queryByRole('list', { name: /^События / })).not.toBeInTheDocument();
});
