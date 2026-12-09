import { useNavigate } from 'react-router-dom';
import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { http, HttpResponse } from 'msw';
import LabReportPage from './LabReportPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { stubViewport } from '../../test/helpers/viewport';

const endpoint = `${API}/public/api/v1/laboratories/lab-1`;
function setupReport() {
    server.use(
        http.get(endpoint, () => HttpResponse.json({ title: 'Основы сетей' })),
        http.get(`${endpoint}/reports/my`, () => new HttpResponse(null, { status: 404 })),
    );
}
function renderReport() {
    return renderPage(<LabReportPage />, '/labs/:labId/report', '/labs/lab-1/report');
}

// Макет m06: вкладок нет — загрузка и история на одном экране; ждём, пока экран отрисуется
async function openUploadTab() {
    await screen.findByRole('heading', { name: 'История версий' });
}

describe('LabReportPage', () => {
    it('opens history by default before the first upload', async () => {
        setupReport();
        renderReport();
        expect(await screen.findByText('Отчёты ещё не загружались')).toBeInTheDocument();
        expect(screen.getByRole('heading', { name: 'Сдайте отчёт' })).toBeInTheDocument();
        // Одна главная кнопка по состоянию; до выбора файла она недоступна
        expect(screen.getByRole('button', { name: 'Сдать отчёт' })).toBeDisabled();
        expect(screen.queryByRole('button', { name: 'История версий' })).not.toBeInTheDocument();
    });
    it('disables submission until a file is selected', async () => {
        setupReport();
        renderReport();
        await openUploadTab();
        expect(await screen.findByRole('button', { name: /^(Сдать отчёт|Загрузить исправленную версию)$/ })).toBeDisabled();
    });
    it.each([true, false])('uploads a file (success: %s)', async success => {
        let fileName = '';
        let fileContent = '';
        let reads = 0;
        setupReport();
        server.use(
            http.get(`${endpoint}/reports/my`, () => {
                reads++;
                return HttpResponse.json({ allowResubmit: true, versions: [] });
            }),
            http.post(`${endpoint}/reports`, async ({ request }) => {
                const form = await request.formData();
                const file = form.get('file') as File;
                fileName = file.name;
                fileContent = await file.text();
                return new HttpResponse(null, { status: success ? 201 : 500 });
            }),
        );
        const { container } = renderReport();
        await openUploadTab();
        const input = container.querySelector<HTMLInputElement>('input[type="file"]')!;
        const user = userEvent.setup();
        await user.upload(input, new File(['report contents'], 'report.pdf', { type: 'application/pdf' }));
        await user.click(screen.getByRole('button', { name: /^(Сдать отчёт|Загрузить исправленную версию)$/ }));
        if (success) {
            expect(await screen.findByText('Отчёты ещё не загружались')).toBeInTheDocument();
            expect(reads).toBe(2);
        } else {
            expect(await screen.findByText('Не удалось загрузить отчёт. Попробуйте ещё раз.')).toBeInTheDocument();
            expect(screen.getByRole('button', { name: /^(Сдать отчёт|Загрузить исправленную версию)$/ })).toBeEnabled();
            expect(screen.getByText('report.pdf')).toBeInTheDocument();
        }
        expect(fileName).toBe('report.pdf');
        expect(fileContent).toBe('report contents');
    });
});

function version(number: number, status = 1) {
    return {
        versionId: `v${number}`, versionNumber: number, status,
        originalFileName: 'report.pdf', fileSizeBytes: 10, points: null,
        teacherComment: null as string | null, checkedByTeacherFullName: null,
        createDateUtc: '2026-01-10T12:00:00Z', fileDownloadUrl: null as string | null,
    };
}
function existingReport(versions: ReturnType<typeof version>[], allowResubmit = true) {
    setupReport();
    server.use(http.get(`${endpoint}/reports/my`, () => HttpResponse.json({
        reportId: 'r1', status: 1, points: null, teacherComment: null, allowResubmit, versions,
    })));
}

describe('report history and resubmission', () => {
    it('shows versions newest first with their statuses and download availability', async () => {
        existingReport([version(1, 3), { ...version(3, 4), fileDownloadUrl: `${API}/download` }, version(2, 2)]);
        renderReport();
        expect(await screen.findByRole('heading', { name: 'История версий' })).toBeInTheDocument();
        const rows = screen.getAllByRole('row').slice(1);
        expect(rows.map(row => within(row).getAllByRole('cell')[0].textContent)).toEqual(['v3', 'v2', 'v1']);
        expect(rows[0]).toHaveTextContent('Принята');
        expect(rows[1]).toHaveTextContent('На проверке');
        expect(rows[2]).toHaveTextContent('Нужны правки');
        expect(within(rows[0]).getByRole('button', { name: 'Скачать' })).toBeInTheDocument();
        expect(within(rows[0]).getByRole('button', { name: 'Предпросмотр' })).toBeInTheDocument();
        expect(within(rows[1]).queryByRole('button')).not.toBeInTheDocument();
    });
    it('shows the comment from the latest revision request', async () => {
        existingReport([
            { ...version(1, 3), teacherComment: 'Старый комментарий' },
            { ...version(2, 3), teacherComment: 'Добавьте выводы' },
            version(3, 1),
        ]);
        renderReport();
        await openUploadTab();
        // Комментарий — в центре экрана, с номером версии (макет m06)
        expect(await screen.findByText('«Добавьте выводы»')).toBeInTheDocument();
        expect(screen.getByText(/^версия 2/)).toBeInTheDocument();
        expect(screen.queryByText('Старый комментарий')).not.toBeInTheDocument();
        expect(screen.getByRole('button', { name: /^(Сдать отчёт|Загрузить исправленную версию)$/ })).toBeDisabled();
    });
    it('makes a link in the teacher comment clickable (ANNA-3)', async () => {
        existingReport([{ ...version(1, 3), teacherComment: 'Пример оформления: https://docs.example.org/report' }]);
        renderReport();
        await openUploadTab();
        const link = await screen.findByRole('link', { name: 'https://docs.example.org/report' });
        expect(link).toHaveAttribute('target', '_blank');
        expect(link.closest('p')).toHaveTextContent('«Пример оформления: https://docs.example.org/report»');
    });
    it('drops the old revision comment once a newer version is accepted (stand check 09.12)', async () => {
        existingReport([
            { ...version(1, 3), teacherComment: 'Добавьте выводы' },
            { ...version(2, 4), teacherComment: 'Отлично' },
        ], false);
        renderReport();
        await openUploadTab();
        expect(await screen.findByText('v2')).toBeInTheDocument();
        expect(screen.queryByText('«Добавьте выводы»')).not.toBeInTheDocument();
    });
    it('keeps the revision comment while the fixed version waits for review', async () => {
        existingReport([{ ...version(1, 3), teacherComment: 'Добавьте выводы' }, version(2, 1)], false);
        renderReport();
        await openUploadTab();
        expect(await screen.findByText('«Добавьте выводы»')).toBeInTheDocument();
    });
    it('hides upload controls when resubmission is forbidden but retains history', async () => {
        existingReport([version(1, 4)], false);
        const { container } = renderReport();
        await openUploadTab();
        expect(await screen.findByText('Повторная загрузка отчёта сейчас недоступна')).toBeInTheDocument();
        expect(screen.queryByRole('button', { name: /^(Сдать отчёт|Загрузить исправленную версию)$/ })).not.toBeInTheDocument();
        expect(container.querySelector('input[type="file"]')).toBeNull();
        expect(screen.getByRole('heading', { name: 'История версий' })).toBeInTheDocument();
        expect(screen.getByText('v1')).toBeInTheDocument();
    });
    it('accepts a dropped file and ignores an empty drop', async () => {
        setupReport();
        const { container } = renderReport();
        await openUploadTab();
        const zone = container.querySelector('input[type="file"]')!.parentElement!;
        fireEvent.drop(zone, { dataTransfer: { files: [] } });
        expect(screen.getByRole('button', { name: /^(Сдать отчёт|Загрузить исправленную версию)$/ })).toBeDisabled();
        fireEvent.drop(zone, { dataTransfer: { files: [new File(['test'], 'dropped.pdf', { type: 'application/pdf' })] } });
        expect(screen.getByText('dropped.pdf')).toBeInTheDocument();
        expect(screen.getByRole('button', { name: /^(Сдать отчёт|Загрузить исправленную версию)$/ })).toBeEnabled();
    });
    it.each([
        ['report.doc', 10, 'Загрузите отчёт в формате PDF или DOCX'],
        ['photo.png', 10, 'Загрузите отчёт в формате PDF или DOCX'],
        ['empty.pdf', 0, 'Файл пустой'],
        ['huge.pdf', 10 * 1024 * 1024 + 1, 'Файл больше 10 МБ'],
    ])('rejects %s before sending', async (name, size, message) => {
        setupReport();
        const { container } = renderReport();
        await openUploadTab();
        const input = container.querySelector<HTMLInputElement>('input[type="file"]')!;
        expect(input).toHaveAttribute('accept', '.pdf,.docx');
        const file = new File(['x'], name);
        Object.defineProperty(file, 'size', { value: size });
        fireEvent.change(input, { target: { files: [file] } });
        expect(await screen.findByRole('alert')).toHaveTextContent(message);
        expect(screen.getByRole('button', { name: /^(Сдать отчёт|Загрузить исправленную версию)$/ })).toBeDisabled();
        expect(screen.queryByText(name)).not.toBeInTheDocument();
    });
    it('retries the selected file after failure and refreshes history on success', async () => {
        setupReport();
        let attempts = 0;
        const names: string[] = [];
        server.use(
            http.post(`${endpoint}/reports`, async ({ request }) => {
                names.push(((await request.formData()).get('file') as File).name);
                attempts++;
                return new HttpResponse(null, { status: attempts === 1 ? 500 : 201 });
            }),
            http.get(`${endpoint}/reports/my`, () => HttpResponse.json({ allowResubmit: true, versions: attempts >= 2 ? [version(1)] : [] })),
        );
        const { container } = renderReport();
        const user = userEvent.setup();
        await openUploadTab();
        await user.upload(container.querySelector<HTMLInputElement>('input[type="file"]')!, new File(['test'], 'retry.pdf', { type: 'application/pdf' }));
        await user.click(screen.getByRole('button', { name: /^(Сдать отчёт|Загрузить исправленную версию)$/ }));
        expect(await screen.findByText('Не удалось загрузить отчёт. Попробуйте ещё раз.')).toBeInTheDocument();
        await user.click(screen.getByRole('button', { name: /^(Сдать отчёт|Загрузить исправленную версию)$/ }));
        expect(await screen.findByText('v1')).toBeInTheDocument();
        expect(names).toEqual(['retry.pdf', 'retry.pdf']);
        expect(screen.queryByText('Не удалось загрузить отчёт. Попробуйте ещё раз.')).not.toBeInTheDocument();
        expect(screen.getByText('Отчёт отправлен. Преподаватель увидит его в очереди проверки.')).toBeInTheDocument();
        expect(screen.getByRole('button', { name: /^(Сдать отчёт|Загрузить исправленную версию)$/ })).toBeDisabled();
    });
    it.each([
        ["attachment; filename*=UTF-8''%D0%BE%D1%82%D1%87%D1%91%D1%82.pdf", 'отчёт.pdf'],
        [null, 'report.pdf'],
    ])('downloads using the server filename or fallback: %s', async (disposition, expectedName) => {
        existingReport([{ ...version(1), fileDownloadUrl: `${API}/download` }]);
        server.use(http.get(`${API}/download`, () => new HttpResponse('PDF contents', {
            headers: {
                'Content-Type': 'application/pdf', ...(disposition ? { 'Content-Disposition': disposition } : {}),
            }
        })));
        const create = vi.fn(() => 'blob:test-report');
        const revoke = vi.fn();
        vi.spyOn(URL, 'createObjectURL').mockImplementation(create);
        vi.spyOn(URL, 'revokeObjectURL').mockImplementation(revoke);
        let downloadedName = '';
        let downloadedHref = '';
        vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
            downloadedName = this.download; downloadedHref = this.href;
        });
        renderReport();
        const user = userEvent.setup();
        await screen.findByRole('heading', { name: 'История версий' });
        await user.click(screen.getByRole('button', { name: 'Скачать' }));
        await waitFor(() => expect(revoke).toHaveBeenCalledWith('blob:test-report'));
        expect(downloadedName).toBe(expectedName);
        expect(downloadedHref).toBe('blob:test-report');
        expect(create).toHaveBeenCalledOnce();
        expect(document.querySelector('a[download]')).toBeNull();
    });
    it.each([['Лабораторные', '/labs'], ['Основы сетей', '/labs/lab-1']])('navigates via breadcrumb %s', async (name, path) => {
        setupReport();
        renderReport();
        await userEvent.setup().click(await screen.findByRole('button', { name }));
        expect(screen.getByLabelText('Current route')).toHaveTextContent(path);
    });
});

it('prevents duplicate submission while the upload is pending', async () => {
    setupReport();
    let release!: () => void;
    const pending = new Promise<void>(resolve => { release = resolve; });
    let requests = 0;
    server.use(http.post(`${endpoint}/reports`, async () => {
        requests++;
        await pending;
        return new HttpResponse(null, { status: 201 });
    }));
    const { container } = renderReport();
    const user = userEvent.setup();
    await openUploadTab();
    await user.upload(container.querySelector<HTMLInputElement>('input[type="file"]')!, new File(['test'], 'pending.pdf', { type: 'application/pdf' }));
    try {
        await user.click(screen.getByRole('button', { name: /^(Сдать отчёт|Загрузить исправленную версию)$/ }));
        const button = screen.getByRole('button', { name: 'Отправка…' });
        expect(button).toBeDisabled();
        await user.click(button);
        await waitFor(() => expect(requests).toBe(1));
    } finally { release(); }
    expect(await screen.findByText('Отчёты ещё не загружались')).toBeInTheDocument();
    expect(requests).toBe(1);
});

it('shows download failure and permits retry', async () => {
    existingReport([{ ...version(1), fileDownloadUrl: `${API}/download` }]);
    let calls = 0; server.use(http.get(`${API}/download`, () => { calls++; return HttpResponse.error(); }));
    renderReport(); const user = userEvent.setup();
    await screen.findByRole('heading', { name: 'История версий' });
    await user.click(screen.getByRole('button', { name: 'Скачать' }));
    expect(await screen.findByText('Не удалось скачать отчёт. Попробуйте ещё раз.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Скачать' }));
    await waitFor(() => expect(calls).toBe(2));
});
it('reports history refresh failure separately after a successful upload', async () => {
    existingReport([version(1)]); let uploaded = false;
    server.use(http.post(`${endpoint}/reports`, () => { uploaded = true; return new HttpResponse(null, { status: 201 }); }),
        http.get(`${endpoint}/reports/my`, () => uploaded ? HttpResponse.error() : HttpResponse.json({ allowResubmit: true, versions: [version(1)] })));
    const { container } = renderReport(); const user = userEvent.setup(); await openUploadTab();
    await user.upload(container.querySelector<HTMLInputElement>('input[type=file]')!, new File(['test'], 'report.pdf', { type: 'application/pdf' }));
    await user.click(screen.getByRole('button', { name: /^(Сдать отчёт|Загрузить исправленную версию)$/ }));
    expect(await screen.findByText('Не удалось обновить историю отчётов. Попробуйте обновить страницу.')).toBeInTheDocument();
    expect(screen.getByText('v1')).toBeInTheDocument();
    expect(screen.getByText('Отчёт отправлен. Преподаватель увидит его в очереди проверки.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /^(Сдать отчёт|Загрузить исправленную версию)$/ })).toBeDisabled();
});
it('clears the previous title, report and selected file when labId changes without unmounting', async () => {
    existingReport([version(1)]);
    server.use(http.get(`${API}/public/api/v1/laboratories/lab-2`, () => HttpResponse.json({ title: 'Другая работа' })),
        http.get(`${API}/public/api/v1/laboratories/lab-2/reports/my`, () => new HttpResponse(null, { status: 404 })));
    function Page() { const navigate = useNavigate(); return <><button onClick={() => navigate('/labs/lab-2/report')}>Другая лабораторная</button><LabReportPage /></>; }
    const { container } = renderPage(<Page />, '/labs/:labId/report', '/labs/lab-1/report'); const user = userEvent.setup();
    await openUploadTab();
    await user.upload(container.querySelector<HTMLInputElement>('input[type=file]')!, new File(['old'], 'old.pdf', { type: 'application/pdf' }));
    await user.click(screen.getByRole('button', { name: 'Другая лабораторная' }));
    expect(await screen.findByText('Другая работа · отчёт')).toBeInTheDocument();
    expect(screen.queryByText('old.pdf')).not.toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Сдайте отчёт' })).toBeInTheDocument();
    expect(screen.getByText('Отчёты ещё не загружались')).toBeInTheDocument(); expect(screen.queryByText('v1')).not.toBeInTheDocument();
});

describe('upload errors (CB-9)', () => {
    async function chooseAndSend(container: HTMLElement) {
        const user = userEvent.setup();
        await openUploadTab();
        await user.upload(container.querySelector<HTMLInputElement>('input[type="file"]')!, new File(['test'], 'report.pdf', { type: 'application/pdf' }));
        await user.click(screen.getByRole('button', { name: /^(Сдать отчёт|Загрузить исправленную версию)$/ }));
        return user;
    }

    it('treats a lost response as success when the version reached the server, without re-sending', async () => {
        setupReport();
        let posts = 0;
        server.use(
            http.post(`${endpoint}/reports`, () => { posts++; return HttpResponse.error(); }),
            http.get(`${endpoint}/reports/my`, () => posts > 0
                ? HttpResponse.json({ allowResubmit: false, versions: [version(1)] })
                : new HttpResponse(null, { status: 404 })),
        );
        const { container } = renderReport();
        await chooseAndSend(container);
        expect(await screen.findByText('v1')).toBeInTheDocument();
        expect(screen.queryByRole('alert')).not.toBeInTheDocument();
        expect(posts).toBe(1);
    });

    it('offers retry after a network failure when nothing was stored', async () => {
        setupReport();
        let posts = 0;
        server.use(
            http.post(`${endpoint}/reports`, () => { posts++; return posts === 1 ? HttpResponse.error() : new HttpResponse(null, { status: 201 }); }),
            http.get(`${endpoint}/reports/my`, () => HttpResponse.json({ allowResubmit: true, versions: posts > 1 ? [version(1)] : [] })),
        );
        const { container } = renderReport();
        const user = await chooseAndSend(container);
        const alert = await screen.findByRole('alert');
        expect(alert).toHaveTextContent('Нет связи с сервером. Проверьте интернет и повторите');
        expect(screen.getByText('report.pdf')).toBeInTheDocument();
        await user.click(within(alert).getByRole('button', { name: 'Повторить отправку' }));
        expect(await screen.findByText('v1')).toBeInTheDocument();
        expect(posts).toBe(2);
    });

    it('explains a conflict by code, refreshes history and offers no blind retry', async () => {
        existingReport([version(1)]);
        server.use(http.post(`${endpoint}/reports`, () => HttpResponse.json({
            code: 'laboratory_report.pending_review', message: 'Предыдущая версия отчета ожидает проверки', traceId: 'trace-409',
        }, { status: 409 })));
        const { container } = renderReport();
        await chooseAndSend(container);
        const alert = await screen.findByRole('alert');
        expect(alert).toHaveTextContent('Предыдущая версия ещё на проверке. Новую можно отправить после ответа преподавателя');
        expect(alert).toHaveTextContent('Код обращения: trace-409');
        expect(within(alert).queryByRole('button')).not.toBeInTheDocument();
    });

    it('shows the size limit message for 413 from the server', async () => {
        setupReport();
        server.use(http.post(`${endpoint}/reports`, () => HttpResponse.json({
            code: 'request.too_large', message: 'Превышен допустимый размер запроса', traceId: 't',
        }, { status: 413 })));
        const { container } = renderReport();
        await chooseAndSend(container);
        expect(await screen.findByRole('alert')).toHaveTextContent('Файл слишком большой. Выберите файл меньше');
    });

    it('retries loading history after a failure', async () => {
        setupReport();
        let reads = 0;
        server.use(http.get(`${endpoint}/reports/my`, () => {
            reads++;
            return reads === 1 ? HttpResponse.json({ code: 'server.internal_error', message: 'x', traceId: 'tr' }, { status: 500 })
                : HttpResponse.json({ allowResubmit: true, versions: [version(2)] });
        }));
        renderReport();
        const alert = await screen.findByRole('alert');
        expect(alert).toHaveTextContent('Не удалось обновить историю отчётов. Попробуйте обновить страницу.');
        await userEvent.setup().click(within(alert).getByRole('button', { name: 'Обновить историю' }));
        expect(await screen.findByText('v2')).toBeInTheDocument();
        expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    });
});

describe('report after the deadline (встреча 04.12: сдача с телефона)', () => {
    const returned = {
        reportId: 'r1', status: 3, points: null, allowResubmit: true,
        versions: [{ versionId: 'v1', versionNumber: 1, originalFileName: 'v1.pdf', fileSizeBytes: 10, status: 3, points: null,
            teacherComment: 'Добавьте вывод', createDateUtc: '2026-11-01T10:00:00Z', fileDownloadUrl: null, checkedByTeacherFullName: 'Анна В.' }],
    };

    it.each([false, true])('shows the comment, no upload form and a way to ask the teacher (phone: %s)', async phone => {
        if (phone) stubViewport({ phone: true });
        server.use(
            http.get(endpoint, () => HttpResponse.json({ title: 'Основы сетей', deadlineAtUtc: '2000-01-01T00:00:00Z' })),
            http.get(`${endpoint}/reports/my`, () => HttpResponse.json(returned)),
        );
        renderReport();
        expect(await screen.findAllByText(/Добавьте вывод/)).not.toHaveLength(0);
        expect(screen.getByText(/Срок сдачи истёк .*Новую версию отправить нельзя/)).toBeInTheDocument();
        expect(screen.queryByRole('button', { name: /Загрузить исправленную версию|Отправить/ })).not.toBeInTheDocument();
        expect(screen.queryByText('Исправьте отчёт и загрузите новую версию.')).not.toBeInTheDocument();
        await userEvent.setup().click(screen.getByRole('button', { name: 'Задать вопрос преподавателю' }));
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/questions/new');
    });

    it('makes links in the phone version history clickable (stand check 09.12)', async () => {
        stubViewport({ phone: true });
        setupReport();
        server.use(http.get(`${endpoint}/reports/my`, () => HttpResponse.json({
            ...returned, versions: [{ ...returned.versions[0], teacherComment: 'См. https://example.org/guide' }],
        })));
        renderReport();
        await userEvent.setup().click(await screen.findByRole('tab', { name: /История/ }));
        expect(await screen.findByRole('link', { name: 'https://example.org/guide' })).toHaveAttribute('target', '_blank');
    });

    it('lets the phone picker open from the file card itself, not only from the button', async () => {
        stubViewport({ phone: true });
        setupReport();
        const { container } = renderReport();
        const card = await screen.findByRole('button', { name: /Добавьте файл отчёта/ });
        const input = container.querySelector<HTMLInputElement>('input[type="file"]')!;
        const click = vi.spyOn(input, 'click');
        await userEvent.setup().click(card);
        expect(click).toHaveBeenCalled();
    });
});
