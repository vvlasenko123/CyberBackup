import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeAll, it, expect, vi } from 'vitest';
import { http, HttpResponse } from 'msw';
import TeacherReportDetailPage from './TeacherReportDetailPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';

// Ленивый чанк просмотрщика грузится заранее: в полном параллельном прогоне первая загрузка модуля бывает дольше таймаута findBy
beforeAll(async () => { await import('../../components/ReportPreview/ReportViewer'); });
const endpoint = `${API}/public/api/v1/teacher/reports/r1`;
const report = { reportId: 'r1', laboratory: { id: 'lab-1', title: 'Сети', maxPoints: 10 },
    student: { id: 's1', fullName: 'Иван', groupName: 'РИ-1' }, status: 1, points: null, teacherComment: null, allowResubmit: false, versions: [] };
it.each([true, false])('reviews a report (accepted=%s), validates points and refreshes data', async accepted => {
    let body: unknown; let reads = 0;
    server.use(http.get(endpoint, () => { reads++; return HttpResponse.json(report); }),
        http.post(`${endpoint}/review`, async ({ request }) => { body = await request.json(); return new HttpResponse(null, { status: 204 }); }));
    renderPage(<TeacherReportDetailPage />, '/teacher/reports/:reportId', '/teacher/reports/r1');
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: 'Принять отчёт' }));
    expect(screen.getByText('Укажите баллы для принятия отчёта')).toBeInTheDocument();
    expect(body).toBeUndefined();
    if (accepted) await user.type(screen.getByRole('spinbutton'), '8');
    else {
        await user.click(screen.getByRole('radio', { name: 'Нужны правки' }));
        await user.click(screen.getByRole('checkbox'));
    }
    await user.type(screen.getByRole('textbox'), ' Комментарий ');
    await user.click(screen.getByRole('button', { name: accepted ? 'Принять отчёт' : 'Запросить правки' }));
    expect(await screen.findByText('Проверка сохранена')).toBeInTheDocument();
    expect(body).toEqual({ status: accepted ? 4 : 3, points: accepted ? 8 : null, comment: 'Комментарий', allowResubmit: !accepted });
    expect(reads).toBe(2);
});
it('retains review fields after failure and retries', async () => {
    let calls = 0;
    server.use(http.get(endpoint, () => HttpResponse.json(report)), http.post(`${endpoint}/review`, () => new HttpResponse(null, { status: ++calls === 1 ? 500 : 204 })));
    renderPage(<TeacherReportDetailPage />, '/teacher/reports/:reportId', '/teacher/reports/r1');
    const user = userEvent.setup();
    await user.type(await screen.findByRole('spinbutton'), '0');
    await user.click(screen.getByRole('button', { name: 'Принять отчёт' }));
    expect(await screen.findByText('Не удалось сохранить проверку. Попробуйте ещё раз.')).toBeInTheDocument();
    expect(screen.getByRole('spinbutton')).toHaveValue(0);
    await user.click(screen.getByRole('button', { name: 'Принять отчёт' }));
    expect(await screen.findByText('Проверка сохранена')).toBeInTheDocument();
});

it.each(['-1', '11'])('rejects points outside the allowed range: %s', async points => {
    server.use(http.get(endpoint, () => HttpResponse.json(report)));
    renderPage(<TeacherReportDetailPage />, '/teacher/reports/:reportId', '/teacher/reports/r1'); const user = userEvent.setup();
    await user.type(await screen.findByRole('spinbutton'), points);
    await user.click(screen.getByRole('button', { name: 'Принять отчёт' }));
    expect(screen.getByText('Баллы должны быть от 0 до максимума за лабораторную')).toBeInTheDocument();
});
it('downloads the selected version through its fallback URL and releases the blob', async () => {
    server.use(http.get(endpoint, () => HttpResponse.json({ ...report, versions: [{ versionId: 'v1', versionNumber: 1, status: 4,
        originalFileName: 'review.pdf', fileSizeBytes: 2048, createDateUtc: '2026-01-01', checkedDateUtc: '2026-01-02', checkedByTeacherFullName: 'Учитель', teacherComment: 'Принято' }] })),
        http.get(`${endpoint}/versions/v1/file`, () => new HttpResponse('pdf', { headers: { 'Content-Type': 'application/pdf' } })));
    const create = vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:review');
    const revoke = vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => {});
    let name = ''; vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function(this: HTMLAnchorElement) { name = this.download; });
    renderPage(<TeacherReportDetailPage />, '/teacher/reports/:reportId', '/teacher/reports/r1');
    // Встроенный просмотр загружает выбранную версию сразу
    expect(await screen.findByTitle('Предпросмотр: review.pdf')).toHaveAttribute('src', 'blob:review#toolbar=0&navpanes=0');
    await userEvent.setup().click(screen.getByRole('button', { name: 'Скачать' }));
    // Ссылка освобождается с задержкой: Safari начинает сохранение асинхронно
    await waitFor(() => expect(revoke).toHaveBeenCalledWith('blob:review'), { timeout: 2500 });
    expect(screen.getByRole('button', { name: 'На весь экран' })).toBeInTheDocument();
    expect(create).toHaveBeenCalledTimes(2); expect(name).toBe('review.pdf'); expect(screen.getByText('Принято')).toBeInTheDocument();
});

it.each([403, 404])('explains a missing or foreign report (%s) and offers the way back', async status => {
    server.use(http.get(endpoint, () => HttpResponse.json({ code: 'laboratory_report.not_found', message: 'Отчет не найден', traceId: 't' }, { status })));
    renderPage(<TeacherReportDetailPage />, '/teacher/reports/:reportId', '/teacher/reports/r1');
    expect(await screen.findByRole('alert')).toHaveTextContent('Отчёт не найден или у вас нет к нему доступа');
    await userEvent.setup().click(screen.getByRole('button', { name: 'К очереди проверки' }));
    expect(screen.getByLabelText('Current route')).toHaveTextContent('/teacher/reports');
});

it('retries loading after a server failure', async () => {
    let reads = 0;
    server.use(http.get(endpoint, () => ++reads === 1
        ? HttpResponse.json({ code: 'server.internal_error', message: 'Внутренняя ошибка сервера', traceId: 'trace-load' }, { status: 500 })
        : HttpResponse.json(report)));
    renderPage(<TeacherReportDetailPage />, '/teacher/reports/:reportId', '/teacher/reports/r1');
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Не удалось загрузить отчёт');
    expect(alert).toHaveTextContent('Код обращения: trace-load');
    await userEvent.setup().click(screen.getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByRole('button', { name: 'Принять отчёт' })).toBeInTheDocument();
});

it('shows a server field error next to the points field', async () => {
    server.use(http.get(endpoint, () => HttpResponse.json(report)),
        http.post(`${endpoint}/review`, () => HttpResponse.json({
            code: 'laboratory_review.points_out_of_range', message: 'Баллы не могут быть больше максимального балла', traceId: 't',
        }, { status: 400 })));
    renderPage(<TeacherReportDetailPage />, '/teacher/reports/:reportId', '/teacher/reports/r1');
    const user = userEvent.setup();
    await user.type(await screen.findByRole('spinbutton'), '5');
    await user.click(screen.getByRole('button', { name: 'Принять отчёт' }));
    expect(await screen.findByText('Баллы не могут быть больше максимального балла')).toBeInTheDocument();
    expect(screen.getByRole('spinbutton')).toHaveAttribute('aria-invalid', 'true');
});

it('explains an already reviewed report and reloads it without a blind retry', async () => {
    let reads = 0;
    server.use(http.get(endpoint, () => { reads++; return HttpResponse.json(report); }),
        http.post(`${endpoint}/review`, () => HttpResponse.json({
            code: 'laboratory_report.not_pending_review', message: 'Проверить можно только отчет в статусе ожидания проверки', traceId: 't409',
        }, { status: 409 })));
    renderPage(<TeacherReportDetailPage />, '/teacher/reports/:reportId', '/teacher/reports/r1');
    const user = userEvent.setup();
    await user.type(await screen.findByRole('spinbutton'), '5');
    await user.click(screen.getByRole('button', { name: 'Принять отчёт' }));
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Этот отчёт уже проверен. Данные на странице обновлены');
    expect(screen.queryByRole('button', { name: 'Повторить сохранение' })).not.toBeInTheDocument();
    await waitFor(() => expect(reads).toBe(2));
});

it('offers retry when saving fails because the network dropped', async () => {
    let calls = 0;
    server.use(http.get(endpoint, () => HttpResponse.json(report)),
        http.post(`${endpoint}/review`, () => ++calls === 1 ? HttpResponse.error() : new HttpResponse(null, { status: 204 })));
    renderPage(<TeacherReportDetailPage />, '/teacher/reports/:reportId', '/teacher/reports/r1');
    const user = userEvent.setup();
    await user.type(await screen.findByRole('spinbutton'), '7');
    await user.click(screen.getByRole('button', { name: 'Принять отчёт' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Нет связи с сервером');
    await user.click(screen.getByRole('button', { name: 'Повторить сохранение' }));
    expect(await screen.findByText('Проверка сохранена')).toBeInTheDocument();
    expect(calls).toBe(2);
});

it('reports a failed download instead of ignoring it', async () => {
    server.use(http.get(endpoint, () => HttpResponse.json({ ...report, versions: [{
        versionId: 'v1', versionNumber: 1, originalFileName: 'r.pdf', fileSizeBytes: 10, status: 1, points: null,
        teacherComment: null, createDateUtc: '2026-01-10T12:00:00Z', checkedByTeacherFullName: null, fileDownloadUrl: `${API}/file`,
    }] })), http.get(`${API}/file`, () => new HttpResponse(null, { status: 404 })));
    renderPage(<TeacherReportDetailPage />, '/teacher/reports/:reportId', '/teacher/reports/r1');
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: 'Скачать' }));
    expect(await screen.findByText('Не удалось скачать файл. Попробуйте ещё раз.')).toBeInTheDocument();
});

it('marks foreign flag submissions on the student report', async () => {
    server.use(http.get(endpoint, () => HttpResponse.json({ ...report, foreignFlagAttempts: [{
        attemptId: 'a1', studentId: 's1', studentFullName: 'Иван', studentGroupName: 'РИ-1',
        ownerId: 's2', ownerFullName: 'Анна Смирнова', attemptedAtUtc: '2026-11-30T09:15:00Z',
    }] })));
    renderPage(<TeacherReportDetailPage />, '/teacher/reports/:reportId', '/teacher/reports/r1');
    const block = await screen.findByRole('region', { name: /Сдан чужой флаг/ });
    expect(block).toHaveTextContent('Анна Смирнова');
    expect(block).toHaveTextContent('сдал(а) флаг студента');
    expect(block.querySelector('time')).toHaveAttribute('dateTime', '2026-11-30T09:15:00Z');
});

it('shows no foreign flag mark when there were none', async () => {
    server.use(http.get(endpoint, () => HttpResponse.json({ ...report, foreignFlagAttempts: [] })));
    renderPage(<TeacherReportDetailPage />, '/teacher/reports/:reportId', '/teacher/reports/r1');
    expect(await screen.findByText('Студент ещё не загрузил файл отчёта')).toBeInTheDocument();
    expect(screen.queryByRole('region', { name: /Сдан чужой флаг/ })).not.toBeInTheDocument();
});
