import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { http, HttpResponse } from 'msw';
import AnalyticsPage from './AnalyticsPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { setSession } from '../../test/helpers/session';
import type { GroupAnalytics, LaboratoryAnalytics } from '../../features/analytics/analyticsApi';

const GROUPS = `${API}/public/api/v1/teacher/groups`;
const ANALYTICS = `${API}/public/api/v1/teacher/analytics/groups/:groupId`;

const groups = [
    { id: 'g-1', name: 'БИБ-01', createdAt: '2026-09-01T00:00:00Z', studentCount: 25, teacherCount: 1 },
    { id: 'g-2', name: 'БИБ-02', createdAt: '2026-09-01T00:00:00Z', studentCount: 0, teacherCount: 1 },
];

const lab = (i: number, overrides: Partial<LaboratoryAnalytics> = {}): LaboratoryAnalytics => ({
    laboratoryId: `lab-${i}`, title: `Работа ${i}`, block: 'Веб', maxPoints: 10, hasFlag: true, deadlineAtUtc: null,
    acceptedCount: 20, submittedCount: 22, completionPercent: 80, averagePoints: 8, revisionRequiredCount: 0,
    revisionRoundCount: 0, flagAttemptCount: 30, averageFlagAttempts: 1.5, flagSolvedCount: 20, hintOpenCount: 0,
    hintStudentCount: 0, ...overrides,
});

const analytics = (overrides: Partial<GroupAnalytics> = {}): GroupAnalytics => ({
    groupId: 'g-1',
    groupName: 'БИБ-01',
    from: '2026-09-08',
    to: '2026-11-30',
    summary: {
        studentCount: 25, laboratoryCount: 7, maxPossiblePoints: 30, averagePoints: 5.6, completionPercent: 26,
        examAllowedCount: 1, lessonsAttended: 8, totalLessons: 10, attendancePercent: 80, studentsWithAttendance: 1,
    },
    distribution: [
        { from: 0, to: 5, studentCount: 15 }, { from: 6, to: 11, studentCount: 7 }, { from: 12, to: 17, studentCount: 0 },
        { from: 18, to: 23, studentCount: 0 }, { from: 24, to: 30, studentCount: 3 },
    ],
    weekly: [
        { weekStart: '2026-11-02', submitted: 6, accepted: 1, revisionRequested: 3, flagsSolved: 1 },
        { weekStart: '2026-11-09', submitted: 0, accepted: 1, revisionRequested: 0, flagsSolved: 1 },
    ],
    laboratories: [
        lab(2, { title: 'SQL-инъекции', completionPercent: 12, acceptedCount: 3, revisionRequiredCount: 3, revisionRoundCount: 4, hasFlag: false, averageFlagAttempts: null }),
        lab(1, { title: 'Разведка', completionPercent: 40, averageFlagAttempts: 3.33, hintOpenCount: 2, hintStudentCount: 1 }),
        lab(3), lab(4), lab(5), lab(6), lab(7),
    ],
    ...overrides,
});

type Captured = { groupId: string; from: string | null; to: string | null };

/** Регистрирует ответы и запоминает параметры каждого запроса аналитики. */
function mockApi(respond: (req: Captured) => Response | GroupAnalytics = () => analytics(), groupList: typeof groups = groups) {
    const requests: Captured[] = [];
    server.use(
        http.get(GROUPS, () => HttpResponse.json(groupList)),
        http.get(ANALYTICS, ({ request, params }) => {
            const url = new URL(request.url);
            const captured = { groupId: String(params.groupId), from: url.searchParams.get('from'), to: url.searchParams.get('to') };
            requests.push(captured);
            const result = respond(captured);
            return result instanceof Response ? result : HttpResponse.json(result);
        }),
    );
    return requests;
}

const render = (entry = '/analytics') => renderPage(<AnalyticsPage />, '/analytics', entry);

beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date(2026, 10, 30, 12, 0));
    setSession('teacher');
});

afterEach(() => {
    vi.useRealTimers();
});

describe('AnalyticsPage', () => {
    it('shows a skeleton, then KPIs of the first group for the last 12 weeks', async () => {
        const requests = mockApi();
        render();

        expect(screen.getAllByRole('status', { name: 'Загрузка аналитики' }).length).toBeGreaterThan(0);
        expect(await screen.findByText('Средний балл')).toBeInTheDocument();

        expect(requests).toEqual([{ groupId: 'g-1', from: '2026-09-08', to: '2026-11-30' }]);
        expect(screen.getByRole('combobox', { name: 'Группа БИБ-01' })).toBeInTheDocument();
        expect(screen.getByRole('textbox', { name: 'С' })).toHaveValue('08.09.2026');
        expect(screen.getByRole('textbox', { name: 'По' })).toHaveValue('30.11.2026');
        expect(screen.getByText('5,6')).toBeInTheDocument();
        expect(screen.getByText('из 30 возможных')).toBeInTheDocument();
        expect(screen.getByText('26%')).toBeInTheDocument();
        expect(screen.getByText('80%')).toBeInTheDocument();
        expect(screen.getByText('8 из 10 занятий')).toBeInTheDocument();
        expect(screen.getByRole('button', { name: '12 нед.' })).toHaveAttribute('aria-pressed', 'true');
    });

    it('says "нет данных" for attendance when there are no planned lessons', async () => {
        mockApi(() => analytics({
            summary: { ...analytics().summary, attendancePercent: null, totalLessons: 0, lessonsAttended: 0, studentsWithAttendance: 0 },
        }));
        render();

        expect(await screen.findByText('Плановых занятий пока нет')).toBeInTheDocument();
        expect(screen.getByText('нет данных')).toBeInTheDocument();
    });

    it('keeps chart data available to screen readers and switches to a visible table', async () => {
        mockApi();
        render();

        const histogram = await screen.findByRole('table', { name: 'Распределение баллов' });
        const rows = within(histogram).getAllByRole('row');
        expect(rows).toHaveLength(6);
        expect(within(rows[2]).getByRole('rowheader')).toHaveTextContent('6–11');
        expect(within(rows[2]).getByRole('cell')).toHaveTextContent('7');
        expect(histogram.closest('.anl-sr-only')).not.toBeNull();

        const weekly = screen.getByRole('table', { name: 'Динамика сдачи по неделям' });
        expect(within(weekly).getAllByRole('row')[1]).toHaveTextContent(/6\s*1\s*3\s*1/);

        const user = userEvent.setup();
        await user.click(within(screen.getByRole('group', { name: 'Вид: Распределение баллов' })).getByRole('button', { name: 'Таблица' }));
        expect(screen.getByRole('table', { name: 'Распределение баллов' })).toHaveClass('anl-table');
    });

    it('lists problem laboratories first, links to them and expands the list', async () => {
        mockApi();
        render();

        const table = (await screen.findByText('SQL-инъекции')).closest('table')!;
        const bodyRows = within(table).getAllByRole('row').slice(1);
        expect(bodyRows).toHaveLength(5);
        expect(bodyRows[0]).toHaveTextContent('SQL-инъекции');
        expect(bodyRows[0]).toHaveTextContent('Проблемная');
        expect(bodyRows[0]).toHaveTextContent('без флага');
        expect(bodyRows[0]).toHaveTextContent('возвратов всего: 4');
        expect(bodyRows[1]).toHaveTextContent('3,3');
        expect(within(bodyRows[0]).getByRole('link', { name: 'SQL-инъекции' })).toHaveAttribute('href', '/labs/lab-2');

        const user = userEvent.setup();
        const toggle = screen.getByRole('button', { name: 'Показать все (7)' });
        expect(toggle).toHaveAttribute('aria-expanded', 'false');
        await user.click(toggle);
        expect(within(table).getAllByRole('row')).toHaveLength(8);
        await user.click(screen.getByRole('link', { name: 'Работа 7' }));
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/labs/lab-7');
    });

    it('tells when the list is cut by the server limit', async () => {
        mockApi(() => analytics({ summary: { ...analytics().summary, laboratoryCount: 140 } }));
        render();
        expect(await screen.findByText('Показаны первые 7 из 140 работ')).toBeInTheDocument();
    });

    it('shows an empty state for a group without students', async () => {
        mockApi(() => analytics({ summary: { ...analytics().summary, studentCount: 0, averagePoints: null, completionPercent: null } }));
        render('/analytics?group=g-2');

        expect(await screen.findByText('В группе нет студентов')).toBeInTheDocument();
        expect(screen.queryByText('Средний балл')).not.toBeInTheDocument();
    });

    it('shows "нет данных за период" and widens the period on request', async () => {
        const empty = analytics().weekly.map(w => ({ ...w, submitted: 0, accepted: 0, revisionRequested: 0, flagsSolved: 0 }));
        const requests = mockApi(() => analytics({ weekly: empty }));
        render();

        expect(await screen.findByText('Нет данных за период')).toBeInTheDocument();
        await userEvent.setup().click(screen.getByRole('button', { name: 'Показать 26 недель' }));

        await waitFor(() => expect(requests).toHaveLength(2));
        expect(requests[1]).toEqual({ groupId: 'g-1', from: '2026-06-02', to: '2026-11-30' });
        expect(screen.getByRole('button', { name: '26 нед.' })).toHaveAttribute('aria-pressed', 'true');
    });

    it('reloads for another group and keeps the old numbers dimmed meanwhile', async () => {
        let release: () => void = () => {};
        const gate = new Promise<void>(resolve => { release = resolve; });
        const requests: string[] = [];
        server.use(
            http.get(GROUPS, () => HttpResponse.json(groups)),
            http.get(ANALYTICS, async ({ params }) => {
                requests.push(String(params.groupId));
                if (params.groupId === 'g-2') {
                    await gate;
                    return HttpResponse.json(analytics({ groupId: 'g-2', groupName: 'БИБ-02', summary: { ...analytics().summary, averagePoints: 9.4 } }));
                }
                return HttpResponse.json(analytics());
            }),
        );
        render();
        await screen.findByText('5,6');

        const user = userEvent.setup();
        await user.click(screen.getByRole('combobox', { name: /^Группа/ }));
        await user.click(screen.getByRole('option', { name: 'БИБ-02' }));
        await waitFor(() => expect(requests).toEqual(['g-1', 'g-2']));
        expect(screen.getByText('5,6').closest('.anl-content')).toHaveAttribute('aria-busy', 'true');

        release();
        expect(await screen.findByText('9,4')).toBeInTheDocument();
        expect(screen.getByText('9,4').closest('.anl-content')).toHaveAttribute('aria-busy', 'false');
    });

    it('validates the period at the field and does not send an invalid one', async () => {
        const requests = mockApi();
        render();
        await screen.findByText('Средний балл');

        const fromInput = screen.getByRole('textbox', { name: 'С' });
        fireEvent.change(fromInput, { target: { value: '15.12.2026' } });

        expect(await screen.findByRole('alert')).toHaveTextContent('Начало позже конца периода');
        expect(fromInput).toHaveAttribute('aria-invalid', 'true');
        expect(requests).toHaveLength(1);

        fireEvent.change(fromInput, { target: { value: '01.11.2026' } });
        await waitFor(() => expect(requests).toHaveLength(2));
        expect(requests[1]).toEqual({ groupId: 'g-1', from: '2026-11-01', to: '2026-11-30' });
        expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    });

    it('uses a valid period and group from the address', async () => {
        const requests = mockApi();
        render('/analytics?group=g-2&from=2026-10-01&to=2026-10-31');
        await screen.findByText('Средний балл');
        expect(requests[0]).toEqual({ groupId: 'g-2', from: '2026-10-01', to: '2026-10-31' });
    });

    it('falls back to defaults for a foreign group or a broken period in the address', async () => {
        const requests = mockApi();
        render('/analytics?group=alien&from=2026-12-01&to=2026-01-01');
        await screen.findByText('Средний балл');
        expect(requests[0]).toEqual({ groupId: 'g-1', from: '2026-09-08', to: '2026-11-30' });
    });

    it('explains a 404 and retries', async () => {
        let fail = true;
        mockApi(() => fail
            ? HttpResponse.json({ code: 'group.not_found', message: 'Группа не найдена' }, { status: 404 })
            : analytics());
        render();

        expect(await screen.findByText('Группа не найдена или вы её не ведёте. Выберите другую группу.')).toBeInTheDocument();
        fail = false;
        await userEvent.setup().click(screen.getByRole('button', { name: 'Повторить' }));
        expect(await screen.findByText('Средний балл')).toBeInTheDocument();
    });

    it('explains a rejected period with the shared error dictionary and shows the trace id', async () => {
        mockApi(() => HttpResponse.json(
            { code: 'analytics.period_invalid', message: 'Период не может быть длиннее 53 недель', traceId: 'trace-42' },
            { status: 400 }));
        render();
        expect(await screen.findByText('Выберите период не длиннее 53 недель: начало — не позже конца')).toBeInTheDocument();
        expect(screen.getByText('trace-42')).toBeInTheDocument();
    });

    it('reports a lost connection with the shared message', async () => {
        mockApi(() => HttpResponse.error());
        render();
        expect(await screen.findByText('Нет связи с сервером. Проверьте интернет и повторите')).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Повторить' })).toBeEnabled();
    });

    it('asks to retry when groups fail to load', async () => {
        let fail = true;
        server.use(
            http.get(GROUPS, () => fail ? HttpResponse.json({ code: 'server.internal_error' }, { status: 500 }) : HttpResponse.json(groups)),
            http.get(ANALYTICS, () => HttpResponse.json(analytics())),
        );
        render();

        expect(await screen.findByText('Не удалось загрузить группы')).toBeInTheDocument();
        expect(screen.getByText('Сервер не ответил. Повторите через минуту.')).toBeInTheDocument();
        fail = false;
        await userEvent.setup().click(screen.getByRole('button', { name: 'Повторить' }));
        expect(await screen.findByText('Средний балл')).toBeInTheDocument();
    });

    it('shows an empty state without groups', async () => {
        mockApi(undefined, []);
        render();
        expect(await screen.findByText('Нет групп')).toBeInTheDocument();
    });

    it('hides teacher-only links for an administrator', async () => {
        setSession('admin');
        mockApi();
        render();

        expect(await screen.findByText('SQL-инъекции')).toBeInTheDocument();
        expect(screen.queryByRole('link', { name: 'SQL-инъекции' })).not.toBeInTheDocument();
        expect(screen.queryByRole('link', { name: 'Открыть ведомость' })).not.toBeInTheDocument();
    });

    it('applies a preset period', async () => {
        const requests = mockApi();
        render();
        await screen.findByText('Средний балл');

        await userEvent.setup().click(screen.getByRole('button', { name: '4 нед.' }));
        await waitFor(() => expect(requests).toHaveLength(2));
        expect(requests[1]).toEqual({ groupId: 'g-1', from: '2026-11-03', to: '2026-11-30' });
        expect(screen.getByRole('link', { name: 'Открыть ведомость' })).toHaveAttribute('href', '/statement');
    });
});

describe('AnalyticsPage period calendar', () => {
    it('picks the start of the period in the calendar and sends it as a date', async () => {
        const requests = mockApi();
        render();
        await screen.findByText('Средний балл');
        const user = userEvent.setup();
        await user.click(screen.getAllByRole('button', { name: 'Выбрать дату' })[0]);
        const dialog = screen.getByRole('dialog', { name: 'Выбор даты' });
        await user.click(within(dialog).getByRole('button', { name: /, 1 сентября 2026/ }));
        expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
        expect(screen.getByRole('textbox', { name: 'С' })).toHaveValue('01.09.2026');
        await waitFor(() => expect(requests.at(-1)).toEqual({ groupId: 'g-1', from: '2026-09-01', to: '2026-11-30' }));
    });
});
