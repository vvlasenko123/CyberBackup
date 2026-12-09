import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { describe, expect, it } from 'vitest';
import ReviewQueuePage from './ReviewQueuePage';
import { API, server } from '../../test/mocks/server';
import { setSession } from '../../test/helpers/session';
import { readReviewFilters, reviewListUrl, reviewPathOf, versionLabel, waitingDuration } from '../../features/review/reviewApi';
import { nextInQueue, readQueueState } from '../TeacherReportDetailPage/reviewQueue';

const DAY = 24 * 60 * 60 * 1000;
const ago = (days: number) => new Date(Date.now() - days * DAY).toISOString();
const item = (id: string, name: string, days: number, extra: object = {}) => ({
    reportId: id, laboratoryId: 'lab-1', laboratoryTitle: 'SQL Workshop', studentId: `s-${id}`, studentFullName: name,
    groupName: 'РИ-101', currentVersionNumber: 1, status: 1, points: null, maxPoints: 150, allowResubmit: false,
    lastSubmitDateUtc: ago(days), ...extra,
});
const summary = { pending: 2, pendingLong: 1, revision: 3, accepted: 14, total: 19, oldestPendingAtUtc: ago(6), longWaitDays: 5 };

const opened: { state: unknown }[] = [];
function Capture() {
    const location = useLocation();
    opened.push({ state: location.state });
    return <output aria-label="Opened">{location.pathname}</output>;
}

function Address() {
    const location = useLocation();
    return <output aria-label="Address">{location.search}</output>;
}

function renderQueue(entry = '/teacher/reports') {
    opened.length = 0;
    window.history.replaceState({}, '', entry);
    return render(<MemoryRouter initialEntries={[entry]}>
        <Routes>
            <Route path="/teacher/reports" element={<><ReviewQueuePage /><Address /></>} />
            <Route path="/teacher/reports/:reportId" element={<Capture />} />
        </Routes>
    </MemoryRouter>);
}

function mockQueue(options: { items?: object[]; total?: number; summary?: object; list?: (url: URL) => Response | undefined } = {}) {
    const requests: URL[] = [];
    const summaries: URL[] = [];
    server.use(
        http.get(`${API}/public/api/v1/teacher/reports/summary`, ({ request }) => {
            summaries.push(new URL(request.url));
            return HttpResponse.json(options.summary ?? summary);
        }),
        http.get(`${API}/public/api/v1/teacher/reports`, ({ request }) => {
            const url = new URL(request.url);
            requests.push(url);
            const custom = options.list?.(url);
            if (custom) return custom;
            const items = options.items ?? [item('r1', 'Ольга Соколова', 6), item('r2', 'Илья Морозов', 1, { currentVersionNumber: 2 })];
            return HttpResponse.json({ items, totalCount: options.total ?? items.length, page: 1, pageSize: 100 });
        }),
        http.get(`${API}/public/api/v1/teacher/groups`, () => HttpResponse.json([{ id: 'g1', name: 'РИ-101' }, { id: 'g2', name: 'КБ-201' }])),
        http.get(`${API}/public/api/v1/teacher/laboratories`, () => HttpResponse.json({ items: [{ id: 'lab-1', title: 'SQL Workshop' }], totalCount: 1 })),
    );
    return { requests, summaries };
}

describe('ReviewQueuePage', () => {
    it('asks the server for the pending queue oldest first and shows how long each work waits', async () => {
        setSession('teacher');
        const { requests } = mockQueue();
        renderQueue();
        expect(screen.getAllByRole('status').length).toBeGreaterThan(0);
        expect(await screen.findByRole('heading', { name: '2 работы ждут проверки' })).toBeInTheDocument();
        expect(screen.getByText('1 ждёт дольше 5 дней.')).toBeInTheDocument();
        const params = requests[0].searchParams;
        expect(params.get('pending')).toBe('true');
        expect(params.get('sort')).toBe('oldest');
        expect(params.get('pageSize')).toBe('100');
        const rows = await screen.findAllByRole('row');
        expect(rows[1]).toHaveTextContent('Ольга Соколова');
        expect(rows[1]).toHaveTextContent('v1 · Сдан');
        expect(rows[1]).toHaveTextContent('6 дней');
        expect(rows[2]).toHaveTextContent('v2 · Исправлен');
        expect(rows[2]).toHaveTextContent('1 день');
        const tabs = screen.getByRole('group', { name: 'Статус отчётов' });
        expect(within(tabs).getByRole('button', { name: /Ждут проверки/ })).toHaveAttribute('aria-pressed', 'true');
        expect(within(tabs).getByRole('button', { name: /Принятые/ })).toHaveTextContent('14');
    });

    it('starts from the oldest work and hands the visible queue and the filtered address to the review screen', async () => {
        setSession('teacher');
        mockQueue();
        renderQueue('/teacher/reports?group=%D0%A0%D0%98-101');
        await userEvent.setup().click(await screen.findByRole('button', { name: 'Начать с самой старой' }));
        expect(screen.getByLabelText('Opened')).toHaveTextContent('/teacher/reports/r1');
        expect(opened.at(-1)?.state).toEqual({ queue: ['r1', 'r2'], from: '/teacher/reports?group=%D0%A0%D0%98-101' });
        // Экран проверки принимает этот адрес возврата и идёт по той же очереди
        const queue = readQueueState(opened.at(-1)?.state);
        expect(queue?.from).toBe('/teacher/reports?group=%D0%A0%D0%98-101');
        expect(nextInQueue(queue!.queue, 'r1')).toBe('r2');
        expect(nextInQueue(queue!.queue, 'r2')).toBeNull();
    });

    it('opens a row with the keyboard', async () => {
        setSession('admin');
        mockQueue();
        renderQueue();
        const button = await screen.findByRole('button', { name: 'Проверить: Илья Морозов, SQL Workshop' });
        button.focus();
        await userEvent.setup().keyboard('{Enter}');
        expect(screen.getByLabelText('Opened')).toHaveTextContent('/teacher/reports/r2');
    });

    it('keeps tab, group, work, search and order in the address and sends them to the server', async () => {
        setSession('teacher');
        const { requests, summaries } = mockQueue();
        renderQueue();
        const user = userEvent.setup();
        await screen.findByText('Ольга Соколова');
        await user.click(screen.getByRole('button', { name: /Принятые/ }));
        await user.click(screen.getByRole('combobox', { name: 'Группа' }));
        await user.click(await screen.findByRole('option', { name: 'КБ-201' }));
        await user.click(screen.getByRole('combobox', { name: 'Работа' }));
        await user.click(await screen.findByRole('option', { name: 'SQL Workshop' }));
        await user.click(screen.getByRole('button', { name: 'Сначала старые' }));
        await user.type(screen.getByRole('searchbox'), 'Ольга');
        await waitFor(() => expect(screen.getByLabelText('Address').textContent).toContain('q='));
        const address = new URLSearchParams(screen.getByLabelText('Address').textContent ?? '');
        expect(Object.fromEntries(address)).toEqual({ tab: 'accepted', sort: 'newest', group: 'КБ-201', lab: 'lab-1', q: 'Ольга' });
        await waitFor(() => expect(requests.at(-1)?.searchParams.get('search')).toBe('Ольга'));
        const last = requests.at(-1)!.searchParams;
        expect(last.get('status')).toBe('4');
        expect(last.get('pending')).toBeNull();
        expect(last.get('groupName')).toBe('КБ-201');
        expect(last.get('laboratoryId')).toBe('lab-1');
        expect(last.get('sort')).toBe('newest');
        expect(summaries.at(-1)?.searchParams.get('groupName')).toBe('КБ-201');
    });

    it('restores the filters from the address after returning from a report', async () => {
        setSession('teacher');
        const { requests } = mockQueue();
        renderQueue('/teacher/reports?tab=revision&group=%D0%A0%D0%98-101&q=SQL');
        await screen.findByText('Ольга Соколова');
        expect(screen.getByRole('button', { name: /Нужны правки/ })).toHaveAttribute('aria-pressed', 'true');
        expect(screen.getByRole('combobox', { name: 'Группа' })).toHaveTextContent('РИ-101');
        expect(screen.getByRole('searchbox')).toHaveValue('SQL');
        expect(requests[0].searchParams.get('status')).toBe('3');
        // Не в очереди по умолчанию — без кнопки «Начать с самой старой»
        expect(screen.queryByRole('button', { name: 'Начать с самой старой' })).not.toBeInTheDocument();
    });

    it('names the order button by the current order and hints what a click does (UI-26)', async () => {
        setSession('teacher');
        mockQueue();
        renderQueue();
        const user = userEvent.setup();
        await screen.findByText('Ольга Соколова');
        expect(document.querySelector('select')).toBeNull();
        const sort = screen.getByRole('button', { name: 'Сначала старые' });
        expect(sort).toHaveTextContent('Сначала старые');
        expect(sort).not.toHaveAttribute('aria-label');
        expect(sort).toHaveAttribute('title', 'Нажмите, чтобы сначала показать новые');
        expect(screen.getByRole('columnheader', { name: 'Ждёт' })).toHaveAttribute('aria-sort', 'ascending');
        await user.click(sort);
        const newest = await screen.findByRole('button', { name: 'Сначала новые' });
        expect(newest).toHaveAttribute('title', 'Нажмите, чтобы сначала показать старые');
        expect(screen.getByRole('columnheader', { name: 'Ждёт' })).toHaveAttribute('aria-sort', 'descending');
        expect(screen.getByLabelText('Address')).toHaveTextContent('sort=newest');
    });

    it('says the queue is clear when nothing waits', async () => {
        setSession('teacher');
        mockQueue({ items: [], summary: { ...summary, pending: 0, pendingLong: 0 } });
        renderQueue();
        expect(await screen.findByRole('heading', { name: 'Новых работ нет' })).toBeInTheDocument();
        expect(screen.getByText('Все работы проверены')).toBeInTheDocument();
    });

    it('offers to reset filters when they hide every work', async () => {
        setSession('teacher');
        mockQueue({ items: [] });
        renderQueue('/teacher/reports?q=%D0%BD%D0%B5%D1%82');
        expect(await screen.findByText('По этим фильтрам работ нет')).toBeInTheDocument();
        await userEvent.setup().click(screen.getByRole('button', { name: 'Сбросить фильтры' }));
        await waitFor(() => expect(screen.getByLabelText('Address')).toHaveTextContent(/^$/));
    });

    it('shows a load error with a retry that loads the queue again', async () => {
        setSession('teacher');
        let calls = 0;
        mockQueue({ list: () => (++calls === 1 ? HttpResponse.json({ code: 'server.internal_error', message: 'x', traceId: 't-1' }, { status: 500 }) : undefined) });
        renderQueue();
        expect(await screen.findByText('Не удалось загрузить очередь. Проверьте соединение и попробуйте снова.')).toBeInTheDocument();
        expect(screen.getByText('t-1')).toBeInTheDocument();
        await userEvent.setup().click(screen.getByRole('button', { name: 'Повторить' }));
        expect(await screen.findByText('Ольга Соколова')).toBeInTheDocument();
    });

    it('loads the next page of a long queue', async () => {
        setSession('teacher');
        const { requests } = mockQueue({
            list: url => url.searchParams.get('page') === '2'
                ? HttpResponse.json({ items: [item('r3', 'Дарья Лебедева', 0.2)], totalCount: 3, page: 2, pageSize: 100 })
                : HttpResponse.json({ items: [item('r1', 'Ольга Соколова', 6), item('r2', 'Илья Морозов', 1)], totalCount: 3, page: 1, pageSize: 100 }),
        });
        renderQueue();
        expect(await screen.findByText('Показано 2 из 3')).toBeInTheDocument();
        await userEvent.setup().click(screen.getByRole('button', { name: 'Показать ещё' }));
        expect(await screen.findByText('Дарья Лебедева')).toBeInTheDocument();
        expect(screen.getByText('4 часа')).toBeInTheDocument();
        expect(requests.at(-1)?.searchParams.get('page')).toBe('2');
        expect(screen.queryByRole('button', { name: 'Показать ещё' })).not.toBeInTheDocument();
    });
});

describe('review queue helpers', () => {
    it('reads unknown address values as the default queue and writes only non-defaults', () => {
        const filters = readReviewFilters(new URLSearchParams('tab=weird&sort=sideways'));
        expect(filters).toEqual({ tab: 'pending', sort: 'oldest', group: '', lab: '', q: '' });
        expect(reviewPathOf(filters)).toBe('/teacher/reports');
        expect(reviewListUrl({ ...filters, tab: 'all', q: '  sql ' }, 2)).toBe('/public/api/v1/teacher/reports?search=sql&sort=oldest&page=2&pageSize=100');
    });

    it('labels versions and waiting time', () => {
        expect(versionLabel({ status: 4, currentVersionNumber: 2, points: 8, maxPoints: 10 }).text).toBe('v2 · Принят · 8 / 10');
        expect(versionLabel({ status: 3, currentVersionNumber: 1, points: null, maxPoints: 10 }).text).toBe('v1 · Нужны правки');
        const now = new Date('2026-12-04T12:00:00Z');
        // Сданный полчаса назад не «ждёт 1 час» (проверка на стенде 09.12)
        expect(waitingDuration('2026-12-04T11:30:00Z', now).label).toBe('меньше часа');
        expect(waitingDuration('2026-12-04T10:30:00Z', now).label).toBe('1 час');
        expect(waitingDuration('2026-11-29T12:00:00Z', now)).toEqual({ label: '5 дней', days: 5 });
        expect(waitingDuration('not a date', now).label).toBe('—');
    });

    it('refuses return addresses outside the app screens', () => {
        expect(readQueueState({ queue: ['a'], from: '//evil.example' })).toBeNull();
        expect(readQueueState({ queue: ['a'], from: 'https://evil.example/teacher/reports' })).toBeNull();
        expect(readQueueState({ queue: ['a'], from: '/teacher/reportsX' })).toBeNull();
        expect(readQueueState({ queue: ['a', 1], from: '/statement?group=1' })).toEqual({ queue: ['a'], from: '/statement?group=1' });
    });
});
