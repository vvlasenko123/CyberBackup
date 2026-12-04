import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { beforeAll, beforeEach, expect, it, vi } from 'vitest';
import { http, HttpResponse } from 'msw';
import TeacherReportDetailPage from './TeacherReportDetailPage';
import { API, server } from '../../test/mocks/server';
import { setSession } from '../../test/helpers/session';

// Ленивый чанк просмотрщика грузится заранее: в полном параллельном прогоне первая загрузка модуля бывает дольше таймаута findBy
beforeAll(async () => { await import('../../components/ReportPreview/ReportViewer'); });

const reportsApi = `${API}/public/api/v1/teacher/reports`;
const version = (n: number, status: number, extra: object = {}) => ({
    versionId: `v${n}`, versionNumber: n, originalFileName: `report-v${n}.pdf`, fileSizeBytes: 1536, contentType: 'application/pdf',
    status, points: null, teacherComment: null, createDateUtc: `2026-01-0${n}T10:00:00Z`, checkedByTeacherFullName: null,
    checkedDateUtc: null, fileDownloadUrl: null, ...extra,
});
const detail = (id: string, versions: object[] = [version(2, 1), version(1, 3, { teacherComment: 'Добавьте выводы', checkedByTeacherFullName: 'Учитель', checkedDateUtc: '2026-01-01T12:00:00Z' })]) => ({
    reportId: id, laboratory: { id: 'lab-1', title: `Работа ${id}`, maxPoints: 10 },
    student: { id: 's1', fullName: `Студент ${id}`, groupName: 'РИ-101' }, status: 1, points: null,
    teacherComment: null, allowResubmit: false, versions,
});

function Destination() {
    const location = useLocation();
    return <output aria-label="Current route">{location.pathname}{location.search}</output>;
}

function renderReview(path: string, state?: object) {
    return render(<MemoryRouter initialEntries={[{ pathname: path.split('?')[0], search: path.includes('?') ? `?${path.split('?')[1]}` : '', state }]}>
        <Routes>
            <Route path="/teacher/reports/:reportId" element={<TeacherReportDetailPage />} />
            <Route path="*" element={<Destination />} />
        </Routes>
    </MemoryRouter>);
}

const served: string[] = [];
beforeEach(() => {
    setSession('teacher');
    served.length = 0;
    HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', ''); };
    vi.spyOn(URL, 'createObjectURL').mockImplementation(() => `blob:${served.at(-1)}`);
    vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => { });
    server.use(http.get(`${reportsApi}/:id/versions/:versionId/file`, ({ params }) => {
        served.push(`${params.id}/${params.versionId}`);
        return new HttpResponse('%PDF-1.7');
    }));
});

it('shows the file, the student and work, the history, the comment and the decision on one screen', async () => {
    server.use(http.get(`${reportsApi}/r1`, () => HttpResponse.json(detail('r1'))));
    renderReview('/teacher/reports/r1');

    expect(await screen.findByTitle('Предпросмотр: report-v2.pdf')).toHaveAttribute('src', 'blob:r1/v2#toolbar=0&navpanes=0');
    expect(screen.getByRole('heading', { name: 'Работа r1' })).toBeInTheDocument();
    expect(screen.getAllByText('Студент r1').length).toBeGreaterThan(0);
    expect(screen.getByText('РИ-101')).toBeInTheDocument();
    const history = screen.getByRole('region', { name: 'История версий' });
    expect(within(history).getAllByRole('button')).toHaveLength(2);
    expect(within(history).getByText('Добавьте выводы')).toBeInTheDocument();
    expect(within(history).getAllByText('1,5 КБ')).toHaveLength(2);
    expect(screen.getByRole('group', { name: 'Решение' })).toBeInTheDocument();
    expect(screen.getByLabelText('Комментарий')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Принять отчёт' })).toBeInTheDocument();
});

it('switches the viewer to an earlier version and remembers it in the address', async () => {
    server.use(http.get(`${reportsApi}/r1`, () => HttpResponse.json(detail('r1'))));
    renderReview('/teacher/reports/r1');
    const user = userEvent.setup();
    await screen.findByTitle('Предпросмотр: report-v2.pdf');

    const older = within(screen.getByRole('region', { name: 'История версий' })).getByRole('button', { name: /v1/ });
    await user.click(older);

    expect(await screen.findByTitle('Предпросмотр: report-v1.pdf')).toHaveAttribute('src', 'blob:r1/v1#toolbar=0&navpanes=0');
    expect(older).toHaveAttribute('aria-pressed', 'true');
    expect(screen.getByRole('heading', { name: 'Версия 1' })).toBeInTheDocument();
});

it('falls back to the latest version when the address names a version of another report', async () => {
    server.use(http.get(`${reportsApi}/r1`, () => HttpResponse.json(detail('r1'))));
    renderReview('/teacher/reports/r1?version=foreign');
    expect(await screen.findByTitle('Предпросмотр: report-v2.pdf')).toBeInTheDocument();
    expect(served).toEqual(['r1/v2']);
});

it('keeps reviewing possible when the file cannot be read', async () => {
    let body: unknown;
    server.use(http.get(`${reportsApi}/r1`, () => HttpResponse.json(detail('r1'))),
        http.get(`${reportsApi}/r1/versions/v2/file`, () => HttpResponse.json({ code: 'server.internal_error', message: 'Внутренняя ошибка сервера', traceId: 't' }, { status: 500 })),
        http.post(`${reportsApi}/r1/review`, async ({ request }) => { body = await request.json(); return new HttpResponse(null, { status: 204 }); }));
    renderReview('/teacher/reports/r1');
    const user = userEvent.setup();

    expect(await screen.findByText('Не удалось открыть документ. Попробуйте ещё раз или скачайте файл.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Скачать оригинал' })).toBeInTheDocument();
    await user.type(screen.getByRole('spinbutton'), '9');
    await user.click(screen.getByRole('button', { name: 'Принять отчёт' }));
    expect(await screen.findByText('Проверка сохранена')).toBeInTheDocument();
    expect(body).toMatchObject({ status: 4, points: 9 });
});

it('explains a report without uploaded files', async () => {
    server.use(http.get(`${reportsApi}/r1`, () => HttpResponse.json(detail('r1', []))));
    renderReview('/teacher/reports/r1');
    expect(await screen.findByText('Студент ещё не загрузил файл отчёта')).toBeInTheDocument();
    expect(served).toEqual([]);
});

it('closes the full-screen preview and returns to the review with the form intact', async () => {
    server.use(http.get(`${reportsApi}/r1`, () => HttpResponse.json(detail('r1'))));
    renderReview('/teacher/reports/r1');
    const user = userEvent.setup();
    await user.type(await screen.findByLabelText('Комментарий'), 'Хорошо');
    const fullscreen = screen.getByRole('button', { name: 'На весь экран' });
    await user.click(fullscreen);
    const dialog = await screen.findByRole('dialog', { name: 'report-v2.pdf' });
    await within(dialog).findByTitle('Предпросмотр: report-v2.pdf');
    await user.click(within(dialog).getByRole('button', { name: 'Закрыть' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(fullscreen).toHaveFocus();
    expect(screen.getByLabelText('Комментарий')).toHaveValue('Хорошо');
});

it('opens the next work of the visible queue and returns to the list with its filters', async () => {
    server.use(http.get(`${reportsApi}/r1`, () => HttpResponse.json(detail('r1'))),
        http.get(`${reportsApi}/r2`, () => HttpResponse.json(detail('r2', [version(1, 1)]))));
    renderReview('/teacher/reports/r1', { queue: ['r1', 'r2'], from: '/teacher/reports?tab=revision&group=G1' });
    const user = userEvent.setup();

    await screen.findByTitle('Предпросмотр: report-v2.pdf');
    await user.type(screen.getByLabelText('Комментарий'), 'Черновик');
    await user.click(screen.getByRole('button', { name: /Следующая работа/ }));

    expect(await screen.findByRole('heading', { name: 'Работа r2' })).toBeInTheDocument();
    expect(screen.getByLabelText('Комментарий')).toHaveValue('');
    const next = screen.getByRole('button', { name: /Следующая работа/ });
    expect(next).toBeDisabled();
    expect(next).toHaveAttribute('title', 'Это последняя работа в очереди');

    await user.click(screen.getByRole('button', { name: 'Проверка' }));
    expect(screen.getByLabelText('Current route')).toHaveTextContent('/teacher/reports?tab=revision&group=G1');
});

it('offers the next work after saving the review', async () => {
    server.use(http.get(`${reportsApi}/r1`, () => HttpResponse.json(detail('r1'))),
        http.post(`${reportsApi}/r1/review`, () => new HttpResponse(null, { status: 204 })),
        http.get(`${reportsApi}/r2`, () => HttpResponse.json(detail('r2', []))));
    renderReview('/teacher/reports/r1', { queue: ['r1', 'r2'], from: '/teacher/reports' });
    const user = userEvent.setup();
    await user.type(await screen.findByRole('spinbutton'), '10');
    await user.click(screen.getByRole('button', { name: 'Принять отчёт' }));
    await screen.findByText('Проверка сохранена');
    const form = screen.getByRole('button', { name: 'Принять отчёт' }).closest('form')!;
    await user.click(within(form).getByRole('button', { name: /Следующая работа/ }));
    expect(await screen.findByRole('heading', { name: 'Работа r2' })).toBeInTheDocument();
});

it('asks the server for the oldest waiting report when opened by a direct link', async () => {
    let query: URLSearchParams | null = null;
    server.use(http.get(`${reportsApi}/r1`, () => HttpResponse.json(detail('r1', []))),
        http.get(reportsApi, ({ request }) => {
            query = new URL(request.url).searchParams;
            // Сервер уже отфильтровал ждущие и упорядочил от старых; текущий отчёт пропускается
            return HttpResponse.json({ items: [
                { reportId: 'r1', status: 1, lastSubmitDateUtc: '2026-01-01T10:00:00Z' },
                { reportId: 'r3', status: 1, lastSubmitDateUtc: '2026-01-02T10:00:00Z' },
            ] });
        }),
        http.get(`${reportsApi}/r3`, () => HttpResponse.json(detail('r3', []))));
    renderReview('/teacher/reports/r1');
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: /Следующая работа/ }));
    expect(await screen.findByRole('heading', { name: 'Работа r3' })).toBeInTheDocument();
    expect(query!.get('pending')).toBe('true');
    expect(query!.get('sort')).toBe('oldest');
});

it('says the queue is empty when nothing else waits and the breadcrumb leads to the report list', async () => {
    server.use(http.get(`${reportsApi}/r1`, () => HttpResponse.json(detail('r1', []))),
        http.get(reportsApi, () => HttpResponse.json({ items: [{ reportId: 'r1', status: 1, lastSubmitDateUtc: '2026-01-01T10:00:00Z' }] })));
    renderReview('/teacher/reports/r1');
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: /Следующая работа/ }));
    await waitFor(() => expect(screen.getByRole('button', { name: /Следующая работа/ })).toBeDisabled());
    await user.click(screen.getByRole('button', { name: 'Проверка' }));
    expect(screen.getByLabelText('Current route')).toHaveTextContent('/teacher/reports');
});

it('shows a reviewed report as a summary with the score, the comment and the decisions, without the form', async () => {
    const accepted = {
        ...detail('r1', [
            version(2, 4, { points: 9, teacherComment: 'Хорошо', checkedByTeacherFullName: 'Ирина Смирнова', checkedDateUtc: '2026-01-03T10:12:00Z' }),
            version(1, 3, { teacherComment: 'Добавьте выводы', checkedByTeacherFullName: 'Ирина Смирнова', checkedDateUtc: '2026-01-01T12:00:00Z' }),
        ]),
        status: 4, points: 9, teacherComment: 'Хорошо',
    };
    server.use(http.get(`${reportsApi}/r1`, () => HttpResponse.json(accepted)),
        http.get(reportsApi, () => HttpResponse.json({ items: [] })));
    renderReview('/teacher/reports/r1', { from: '/teacher/reports?status=pending', queue: ['r1'] });
    const user = userEvent.setup();

    const summary = await screen.findByRole('region', { name: 'Итог проверки' });
    expect(within(summary).getByText('9')).toBeInTheDocument();
    expect(within(summary).getByText('из 10 баллов')).toBeInTheDocument();
    expect(within(summary).getByText(/Принято · Ирина Смирнова/)).toBeInTheDocument();
    expect(screen.getByRole('region', { name: 'Комментарий студенту' })).toHaveTextContent('Хорошо');
    const history = screen.getByRole('region', { name: 'История решений' });
    expect(within(history).getAllByRole('listitem')).toHaveLength(2);
    expect(within(history).getAllByRole('listitem')[0]).toHaveTextContent('версия 2: принято, 9 (Ирина Смирнова)');
    expect(screen.queryByRole('button', { name: 'Принять отчёт' })).not.toBeInTheDocument();
    expect(screen.queryByRole('spinbutton')).not.toBeInTheDocument();
    expect(screen.getAllByRole('button', { name: /Следующая работа/ })).toHaveLength(1);

    await user.click(screen.getByRole('button', { name: 'К очереди' }));
    expect(await screen.findByLabelText('Current route')).toHaveTextContent('/teacher/reports?status=pending');
});

it('summarises a report sent back for revision and says whether a new version may come', async () => {
    const revision = { ...detail('r1', [version(1, 3, { teacherComment: 'Добавьте выводы', checkedByTeacherFullName: 'Учитель', checkedDateUtc: '2026-01-01T12:00:00Z' })]),
        status: 3, teacherComment: 'Добавьте выводы', allowResubmit: true };
    server.use(http.get(`${reportsApi}/r1`, () => HttpResponse.json(revision)));
    renderReview('/teacher/reports/r1');

    const summary = await screen.findByRole('region', { name: 'Итог проверки' });
    expect(within(summary).getAllByText('Нужны правки').length).toBeGreaterThan(0);
    expect(screen.getByText('Студент может загрузить новую версию — она появится в очереди проверки.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Запросить правки' })).not.toBeInTheDocument();
});
