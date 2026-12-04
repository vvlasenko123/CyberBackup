import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, it, expect } from 'vitest';
import { http, HttpResponse } from 'msw';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import StatementPage from './StatementPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { setSession } from '../../test/helpers/session';
import { admissionPlan, cellOf, columnQueue, labStatusOf, shortTitle, type MatrixRow, type MyGradebook } from './statementLogic';

function pending() {
    let release!: () => void;
    const promise = new Promise<void>(resolve => { release = resolve; });
    return { promise, release };
}

const gradebook = (extra: Partial<MyGradebook> = {}): MyGradebook => ({
    attendancePercent: 86, isExamAllowed: false, hasAutomaticGrade: false, totalPoints: 150,
    laboratories: [
        { laboratoryId: 'sql', title: 'SQL Workshop', laboratoryStatus: 3, status: 4, points: 150, maxPoints: 150 },
        { laboratoryId: 'xss', title: 'XSS Workshop', laboratoryStatus: 0, status: 0, maxPoints: 200 },
        { laboratoryId: 'csrf', title: 'CSRF', laboratoryStatus: 2, status: 1, maxPoints: 120 },
        { laboratoryId: 'bof', title: 'Buffer Overflow Basics', laboratoryStatus: 4, status: 3, maxPoints: 400, teacherComment: 'Добавьте скриншоты команд' },
    ],
    ...extra,
});

describe('student gradebook', () => {
    it('explains an undecided admission in grey with what to do now, one status per work', async () => {
        setSession();
        server.use(http.get(`${API}/public/api/v1/gradebook/my`, () => HttpResponse.json(gradebook())));
        renderPage(<StatementPage />);
        expect(screen.getByRole('status', { name: 'Загрузка ведомости' })).toHaveAttribute('aria-busy', 'true');
        const hero = await screen.findByRole('region', { name: 'Пока не решён' });
        expect(within(hero).queryByText('Нет')).not.toBeInTheDocument();
        expect(within(hero).getByText(/отметит допуск в конце семестра/)).toBeInTheDocument();
        expect(within(hero).getByRole('link', { name: 'Исправить 1 отчёт' })).toHaveAttribute('href', '/labs/bof/report');
        expect(within(hero).getByRole('link', { name: 'Сдать отчёты по 1 работе' })).toHaveAttribute('href', '/labs');
        expect(within(hero).getByText('1 отчёт ждёт проверки')).toBeInTheDocument();
        expect(within(hero).getByText('Принято 1 из 4 отчёта')).toBeInTheDocument();
        expect(within(hero).getByText('86%')).toBeInTheDocument();
        expect(within(hero).getByText('баллов из 870')).toBeInTheDocument();
        const rows = screen.getAllByRole('row').slice(1);
        expect(rows.map(row => within(row).getAllByRole('cell')[1].textContent)).toEqual(['Принят', 'Не начата', 'На проверке', 'Нужны правки']);
        expect(rows[0]).toHaveTextContent('150 / 150');
        expect(rows[3]).toHaveTextContent('«Добавьте скриншоты команд»');
    });

    it('shows a granted admission without a to-do list of red flags', async () => {
        setSession();
        server.use(http.get(`${API}/public/api/v1/gradebook/my`, () => HttpResponse.json(gradebook({
            isExamAllowed: true, laboratories: [{ laboratoryId: 'sql', title: 'SQL Workshop', laboratoryStatus: 3, status: 4, points: 150, maxPoints: 150 }],
        }))));
        renderPage(<StatementPage />);
        const hero = await screen.findByRole('region', { name: 'Допущен' });
        expect(within(hero).getByText('Все отчёты приняты')).toBeInTheDocument();
        expect(within(hero).queryByRole('link')).not.toBeInTheDocument();
    });

    it('shows a load error with a retry', async () => {
        setSession(); let calls = 0;
        server.use(http.get(`${API}/public/api/v1/gradebook/my`, () => (++calls === 1
            ? HttpResponse.json({ code: 'server.internal_error', traceId: 'trace-stmt' }, { status: 500 })
            : HttpResponse.json(gradebook({ laboratories: [] })))));
        renderPage(<StatementPage />);
        const alert = await screen.findByRole('alert');
        expect(alert).toHaveTextContent('Не удалось загрузить ведомость');
        expect(alert).toHaveTextContent('trace-stmt');
        await userEvent.setup().click(within(alert).getByRole('button', { name: 'Повторить' }));
        expect(await screen.findByText('Работ пока нет')).toBeInTheDocument();
    });
});

const matrix = (extra: object = {}) => ({
    laboratories: [
        { laboratoryId: 'sql', title: 'SQL Workshop', maxPoints: 150 },
        { laboratoryId: 'xss', title: 'XSS Workshop', maxPoints: 200 },
    ],
    items: [
        { studentId: 's1', fullName: 'Куст Глеб', groupName: 'РИ-101', attendancePercent: 86, lessonsAttended: 12, totalLessons: 14, isExamAllowed: false, hasAutomaticGrade: false, totalPoints: 150,
            cells: [{ laboratoryId: 'sql', reportId: 'r1', status: 4, points: 150, flagSubmitted: true }, { laboratoryId: 'xss', reportId: 'r2', status: 1, points: null, flagSubmitted: false }] },
        { studentId: 's2', fullName: 'Анна Иванова', groupName: 'РИ-101', attendancePercent: 92, lessonsAttended: 13, totalLessons: 14, isExamAllowed: true, hasAutomaticGrade: false, totalPoints: 0,
            cells: [{ laboratoryId: 'xss', reportId: 'r3', status: 3, points: null, flagSubmitted: false }, { laboratoryId: 'sql', reportId: null, status: 0, points: null, flagSubmitted: true }] },
    ],
    totalCount: 2, page: 1, pageSize: 100, laboratoriesTruncated: false, maxColumns: 60,
    ...extra,
});

function teacherServer(options: { groups?: object[]; onMatrix?: (url: URL) => Response | undefined | Promise<Response | undefined> } = {}) {
    const requests: URL[] = [];
    server.use(
        http.get(`${API}/public/api/v1/teacher/groups`, () => HttpResponse.json(options.groups ?? [{ id: 'g1', name: 'РИ-101' }, { id: 'g2', name: 'КБ-201' }])),
        http.get(`${API}/public/api/v1/teacher/gradebook/matrix`, async ({ request }) => {
            const url = new URL(request.url);
            requests.push(url);
            return (await options.onMatrix?.(url)) ?? HttpResponse.json(matrix());
        }),
    );
    return requests;
}

function Address() {
    const location = useLocation();
    return <output aria-label="Address">{location.pathname + location.search}</output>;
}

function renderTeacher(entry = '/statement') {
    const opened: unknown[] = [];
    function Report() {
        const location = useLocation();
        opened.push(location.state);
        return <output aria-label="Report">{location.pathname}</output>;
    }
    window.history.replaceState({}, '', entry);
    render(<MemoryRouter initialEntries={[entry]}>
        <Routes>
            <Route path="/statement" element={<><StatementPage /><Address /></>} />
            <Route path="/teacher/reports/:id" element={<Report />} />
        </Routes>
    </MemoryRouter>);
    return opened;
}

describe('teacher gradebook matrix', () => {
    it('opens the first group, shows statuses and points per work and opens a report with the column queue', async () => {
        setSession('teacher');
        const requests = teacherServer();
        const opened = renderTeacher();
        expect(screen.getAllByRole('status', { name: 'Загрузка ведомости группы' }).length).toBeGreaterThan(0);
        const table = await screen.findByRole('table', { name: 'Ведомость группы РИ-101' });
        expect(requests[0].searchParams.get('groupName')).toBe('РИ-101');
        expect(screen.getByRole('button', { name: 'РИ-101' })).toHaveAttribute('aria-pressed', 'true');
        const [, first, second] = within(table).getAllByRole('row');
        expect(within(first).getByRole('button', { name: /SQL Workshop: Принят, 150 из 150/ })).toHaveTextContent('150');
        expect(within(first).getByRole('button', { name: /XSS Workshop: На проверке/ })).toHaveTextContent('…');
        expect(within(second).getByRole('button', { name: /XSS Workshop: Нужны правки/ })).toHaveTextContent('!');
        expect(within(second).getByText('SQL Workshop: Сдан флаг, нет отчёта')).toBeInTheDocument();
        expect(within(first).getByRole('button', { name: /Не отмечен/ })).toBeInTheDocument();
        expect(within(second).getByRole('button', { name: /Допущен/ })).toBeInTheDocument();
        await userEvent.setup().click(within(first).getByRole('button', { name: /XSS Workshop: На проверке/ }));
        expect(screen.getByLabelText('Report')).toHaveTextContent('/teacher/reports/r2');
        expect(opened.at(-1)).toEqual({ queue: ['r2', 'r3'], from: '/statement' });
    });

    it('keeps the group and search in the address and asks the server again', async () => {
        setSession('teacher');
        const requests = teacherServer();
        renderTeacher('/statement?group=%D0%9A%D0%91-201');
        await screen.findByRole('table', { name: 'Ведомость группы КБ-201' });
        const user = userEvent.setup();
        await user.click(screen.getByRole('button', { name: 'РИ-101' }));
        await user.type(screen.getByRole('searchbox', { name: 'Поиск по студентам' }), 'Анна{Enter}');
        await waitFor(() => expect(requests.at(-1)?.searchParams.get('search')).toBe('Анна'));
        expect(requests.at(-1)?.searchParams.get('groupName')).toBe('РИ-101');
        expect(decodeURIComponent(screen.getByLabelText('Address').textContent ?? '')).toBe('/statement?group=РИ-101&q=Анна');
    });

    it('saves attendance and admission from the dialog and reloads the matrix', async () => {
        setSession('teacher'); let body: unknown;
        const requests = teacherServer();
        server.use(http.put(`${API}/public/api/v1/teacher/gradebook/s1`, async ({ request }) => { body = await request.json(); return new HttpResponse(null, { status: 204 }); }));
        renderTeacher();
        const user = userEvent.setup();
        await user.click(await screen.findByRole('button', { name: /Не отмечен\. Изменить посещаемость и допуск: Куст Глеб/ }));
        const dialog = screen.getByRole('dialog', { name: 'Куст Глеб' });
        const attended = within(dialog).getByRole('textbox', { name: 'Посещено' });
        await user.clear(attended); await user.type(attended, '7');
        await user.click(within(dialog).getAllByRole('checkbox')[0]);
        await user.click(within(dialog).getByRole('button', { name: 'Сохранить' }));
        await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
        expect(body).toEqual({ lessonsAttended: 7, totalLessons: 14, isExamAllowed: true, hasAutomaticGrade: false });
        await waitFor(() => expect(requests.length).toBe(2));
    });

    it('explains a failed export (429) through the shared error banner and lets the user retry', async () => {
        setSession('teacher'); let calls = 0;
        teacherServer();
        server.use(http.get(`${API}/public/api/v1/teacher/gradebook/export`, () => (++calls === 1
            ? HttpResponse.json({ code: 'auth.rate_limited', message: 'x', traceId: 'trace-export' }, { status: 429, headers: { 'Retry-After': '30' } })
            : HttpResponse.error())));
        renderTeacher();
        await screen.findByRole('table');
        const user = userEvent.setup();
        await user.click(screen.getByRole('button', { name: 'Экспорт в Excel' }));
        const alert = await screen.findByRole('alert');
        expect(alert).toHaveTextContent('trace-export');
        expect(alert).toHaveTextContent('Сейчас выгружают другие ведомости. Повторите через 30 с');
        await user.click(within(alert).getByRole('button', { name: 'Повторить' }));
        await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent('Нет связи с сервером'));
    });

    it('shows a server failure of the export with a retry and keeps the matrix', async () => {
        setSession('teacher');
        teacherServer();
        server.use(http.get(`${API}/public/api/v1/teacher/gradebook/export`, () =>
            HttpResponse.json({ code: 'server.internal_error', message: 'Internal', traceId: 't-500' }, { status: 500 })));
        renderTeacher();
        await screen.findByRole('table');
        await userEvent.setup().click(screen.getByRole('button', { name: 'Экспорт в Excel' }));
        const alert = await screen.findByRole('alert');
        expect(alert).toHaveTextContent('Не удалось выгрузить ведомость');
        expect(within(alert).getByRole('button', { name: 'Повторить' })).toBeEnabled();
        expect(screen.getByRole('button', { name: 'Экспорт в Excel' })).toBeEnabled();
        expect(screen.getByRole('table', { name: 'Ведомость группы РИ-101' })).toBeInTheDocument();
    });

    it('does not offer a retry when the export is forbidden', async () => {
        setSession('teacher');
        teacherServer();
        server.use(http.get(`${API}/public/api/v1/teacher/gradebook/export`, () =>
            HttpResponse.json({ code: 'auth.forbidden', message: 'Недостаточно прав', traceId: 't-403' }, { status: 403 })));
        renderTeacher();
        await screen.findByRole('table');
        await userEvent.setup().click(screen.getByRole('button', { name: 'Экспорт в Excel' }));
        const alert = await screen.findByRole('alert');
        expect(alert).toHaveTextContent('t-403');
        expect(within(alert).queryByRole('button')).toBeNull();
    });

    it('shows a table error with retry and keeps the toolbar', async () => {
        setSession('teacher'); let calls = 0; const gate = pending();
        teacherServer({ onMatrix: async () => {
            calls += 1;
            if (calls === 1) { await gate.promise; return HttpResponse.json({ code: 'server.internal_error' }, { status: 500 }); }
            return undefined;
        } });
        renderTeacher();
        expect(await screen.findByRole('searchbox', { name: 'Поиск по студентам' })).toBeInTheDocument();
        await act(async () => gate.release());
        const alert = await screen.findByRole('alert');
        expect(alert).toHaveTextContent('Не удалось загрузить ведомость группы');
        await userEvent.setup().click(within(alert).getByRole('button', { name: 'Повторить' }));
        expect(await screen.findByText('Куст Глеб')).toBeInTheDocument();
    });

    it('lets the latest group win when an older answer arrives later', async () => {
        setSession('teacher'); const slow = pending();
        teacherServer({ onMatrix: async url => {
            if (url.searchParams.get('groupName') === 'КБ-201') {
                await slow.promise;
                return HttpResponse.json(matrix({ items: [{ ...matrix().items[0], studentId: 'old', fullName: 'Старый ответ' }] }));
            }
            return undefined;
        } });
        renderTeacher();
        await screen.findByText('Куст Глеб');
        const user = userEvent.setup();
        await user.click(screen.getByRole('button', { name: 'КБ-201' }));
        await user.click(screen.getByRole('button', { name: 'РИ-101' }));
        expect(await screen.findByText('Куст Глеб')).toBeInTheDocument();
        await act(async () => slow.release());
        expect(screen.queryByText('Старый ответ')).not.toBeInTheDocument();
    });

    it('picks a group from the dropdown when the teacher has many groups', async () => {
        setSession('teacher');
        const groups = Array.from({ length: 7 }, (_, i) => ({ id: `g${i}`, name: `ГР-${i + 1}` }));
        const requests = teacherServer({ groups });
        renderTeacher();
        const picker = await screen.findByRole('combobox', { name: 'Группа' });
        expect(document.querySelector('select')).toBeNull();
        expect(picker).toHaveTextContent('ГР-1');
        const user = userEvent.setup();
        await user.click(picker);
        await user.click(screen.getByRole('option', { name: 'ГР-5' }));
        await waitFor(() => expect(requests.at(-1)?.searchParams.get('groupName')).toBe('ГР-5'));
        expect(decodeURIComponent(screen.getByLabelText('Address').textContent ?? '')).toContain('group=ГР-5');
    });

    it('tells a teacher without groups where the gradebook will appear', async () => {
        setSession('teacher');
        teacherServer({ groups: [], onMatrix: () => HttpResponse.json(matrix({ items: [], laboratories: [], totalCount: 0 })) });
        renderTeacher();
        expect(await screen.findByText(/У вас пока нет групп/)).toBeInTheDocument();
    });
});

describe('gradebook logic', () => {
    it('picks one status per work, report first', () => {
        expect(labStatusOf({ laboratoryStatus: 3, status: 0 }).label).toBe('Флаг сдан');
        expect(labStatusOf({ laboratoryStatus: 3, status: 4 }).label).toBe('Принят');
        expect(labStatusOf({ laboratoryStatus: 1, status: 0 }).label).toBe('В работе');
        expect(labStatusOf({ laboratoryStatus: 4, status: 3 }).tone).toBe('warning');
    });

    it('never treats a missing teacher mark as a refusal', () => {
        const plan = admissionPlan(gradebook({ laboratories: [] }));
        expect(plan.title).toBe('Пока не решён');
        expect(plan.steps.map(step => step.key)).toEqual(['attendance']);
    });

    it('describes matrix cells, short titles and the column queue', () => {
        expect(cellOf(undefined)).toEqual({ kind: 'empty', text: '—', label: 'Не начата' });
        expect(cellOf({ laboratoryId: 'a', status: 0, flagSubmitted: true }).kind).toBe('flag');
        expect(cellOf({ laboratoryId: 'a', status: 4, points: null, flagSubmitted: false }).text).toBe('✓');
        expect(shortTitle('SQL Workshop')).toBe('SQL');
        expect(shortTitle('Переполнение буфера')).toBe('Переполне…');
        expect(columnQueue(matrix().items as MatrixRow[], 'xss')).toEqual(['r2', 'r3']);
    });
});
