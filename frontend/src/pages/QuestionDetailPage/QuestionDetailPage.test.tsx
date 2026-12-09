import { act, fireEvent, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { it, expect, vi, beforeEach, afterEach } from 'vitest';
import { http, HttpResponse } from 'msw';
import QuestionDetailPage from './QuestionDetailPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { setSession } from '../../test/helpers/session';
const originalShowModal = Object.getOwnPropertyDescriptor(HTMLDialogElement.prototype, 'showModal');
beforeEach(() => Object.defineProperty(HTMLDialogElement.prototype, 'showModal', { configurable: true, value: function (this: HTMLDialogElement) { this.setAttribute('open', ''); } }));
afterEach(() => {
    if (originalShowModal) Object.defineProperty(HTMLDialogElement.prototype, 'showModal', originalShowModal);
    else Reflect.deleteProperty(HTMLDialogElement.prototype, 'showModal');
});
it.each(['student', 'teacher'])('sends, retries and closes a question as %s', async role => {
    setSession(role);
    const endpoint = `${API}/public/api/v1/${role === 'teacher' ? 'teacher/' : ''}questions/q1`;
    const question = { id: 'q1', description: 'Как начать?', studentFullName: 'Иван', studentGroupName: 'РИ-1', laboratoryTitle: null, status: 0, createdAtUtc: '2026-01-01', messages: [] as object[] };
    let calls = 0; let body: unknown; let closed = 0;
    server.use(http.get(endpoint, () => HttpResponse.json(question)),
        http.post(`${endpoint}/${role === 'teacher' ? 'reply' : 'message'}`, async ({ request }) => {
            body = await request.json(); if (++calls === 1) return HttpResponse.error();
            question.messages = [{ id: 'm1', senderFullName: 'Иван', isFromTeacher: role === 'teacher', content: 'Ответ', createdAtUtc: '2026-01-01' }];
            return new HttpResponse(null, { status: 204 });
        }), http.post(`${endpoint}/close`, () => { closed++; question.status = 2; return new HttpResponse(null, { status: 204 }); }));
    renderPage(<QuestionDetailPage />, '/questions/:questionId', '/questions/q1'); const user = userEvent.setup();
    const input = await screen.findByRole('textbox'); await user.type(input, ' Ответ ');
    await user.click(screen.getByRole('button', { name: /Отправить/ }));
    // Сетевой сбой называется прямо; текст остаётся для повтора
    expect(await screen.findByText('Нет связи с сервером. Проверьте интернет и повторите')).toBeInTheDocument(); expect(input).toHaveValue(' Ответ ');
    await user.click(screen.getByRole('button', { name: /Отправить/ }));
    expect(await screen.findByText('Ответ')).toBeInTheDocument(); expect(body).toEqual({ content: 'Ответ' });
    await user.click(screen.getByRole('button', { name: 'Закрыть' }));
    expect(screen.getByRole('dialog', { name: 'Закрыть вопрос?' })).toBeInTheDocument();
    expect(closed).toBe(0);
    await user.click(screen.getByRole('button', { name: 'Отмена' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(closed).toBe(0);
    await user.click(screen.getByRole('button', { name: 'Закрыть' }));
    fireEvent(screen.getByRole('dialog'), new Event('cancel', { cancelable: true }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Закрыть' }));
    await user.click(screen.getByRole('button', { name: 'Закрыть вопрос' }));
    await waitFor(() => expect(screen.queryByRole('textbox')).not.toBeInTheDocument()); expect(closed).toBe(1);
});

it.each(['student', 'teacher'])('sends files without text and preserves them for retry as %s', async role => {
    setSession(role);
    const endpoint = `${API}/public/api/v1/${role === 'teacher' ? 'teacher/' : ''}questions/q1`;
    const question = { id: 'q1', description: 'Вопрос', status: 0, createdAtUtc: '2026-01-01', messages: [] as object[] };
    let calls = 0;
    let names: string[] = [];
    server.use(http.get(endpoint, () => HttpResponse.json(question)),
        http.post(`${endpoint}/${role === 'teacher' ? 'reply' : 'message'}/attachments`, async ({ request }) => {
            const body = await request.formData();
            expect(body.get('content')).toBe('');
            names = body.getAll('files').map(file => (file as File).name);
            if (++calls === 1) return new HttpResponse(null, { status: 500 });
            question.messages = [{
                id: 'm1', senderFullName: 'Иван', isFromTeacher: role === 'teacher', content: '', createdAtUtc: '2026-01-01',
                attachments: [{ id: 'a1', fileName: 'report.pdf', contentType: 'application/pdf', sizeBytes: 10 }]
            }];
            return new HttpResponse(null, { status: 204 });
        }));
    renderPage(<QuestionDetailPage />, '/questions/:questionId', '/questions/q1');
    const user = userEvent.setup();
    await user.upload(await screen.findByLabelText('Вложения'), [new File(['pdf'], 'report.pdf'), new File(['docx'], 'draft.docx')]);
    await user.click(screen.getByRole('button', { name: 'Удалить draft.docx' }));
    await user.click(screen.getByRole('button', { name: 'Отправить' }));
    expect(await screen.findByText('Не удалось отправить сообщение')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Удалить report.pdf' })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Отправить' }));
    expect(await screen.findByRole('button', { name: 'Скачать report.pdf' })).toBeInTheDocument();
    expect(names).toEqual(['report.pdf']);
    expect(screen.queryByRole('button', { name: 'Удалить report.pdf' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Отправить' })).toBeDisabled();
});

it('rejects invalid files and more than five attachments', async () => {
    setSession('student');
    server.use(http.get(`${API}/public/api/v1/questions/q1`, () => HttpResponse.json({
        id: 'q1', description: 'Вопрос', status: 0, createdAtUtc: '2026-01-01', messages: [],
    })));
    renderPage(<QuestionDetailPage />, '/questions/:questionId', '/questions/q1');
    const user = userEvent.setup({ applyAccept: false });
    const input = await screen.findByLabelText('Вложения');
    for (const file of [new File(['bad'], 'script.svg'), new File(['RIFF'], 'image.webp'), new File([], 'empty.pdf'), new File([new Uint8Array(10 * 1024 * 1024 + 1)], 'large.pdf')]) {
        await user.upload(input, file);
        expect(screen.getByText(/Выберите непустые/)).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Отправить' })).toBeDisabled();
    }
    await user.upload(input, Array.from({ length: 6 }, (_, i) => new File(['pdf'], `${i}.pdf`)));
    expect(screen.getByText('Можно прикрепить до 5 файлов')).toBeInTheDocument();
});

it('previews an attachment from a closed chat through the authenticated endpoint', async () => {
    setSession('student');
    const originalShowModal = Object.getOwnPropertyDescriptor(HTMLDialogElement.prototype, 'showModal');
    Object.defineProperty(HTMLDialogElement.prototype, 'showModal', { configurable: true, value: function (this: HTMLDialogElement) { this.setAttribute('open', ''); } });
    const originalCreate = Object.getOwnPropertyDescriptor(URL, 'createObjectURL');
    const originalRevoke = Object.getOwnPropertyDescriptor(URL, 'revokeObjectURL');
    const revoke = vi.fn();
    Object.defineProperty(URL, 'createObjectURL', { configurable: true, value: vi.fn(() => 'blob:preview') });
    Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: revoke });
    let downloaded = false;
    server.use(http.get(`${API}/public/api/v1/questions/q1`, () => HttpResponse.json({
        id: 'q1', description: 'Вопрос', status: 2, createdAtUtc: '2026-01-01', messages: [
            {
                id: 'm1', senderFullName: 'Иван', content: '', isFromTeacher: false, createdAtUtc: '2026-01-01',
                attachments: [{ id: 'a1', fileName: 'image.png', contentType: 'image/png', sizeBytes: 12 }]
            },
        ],
    })), http.get(`${API}/public/api/v1/questions/q1/attachments/a1`, ({ request }) => {
        expect(request.headers.get('Authorization')).toMatch(/^Bearer /);
        downloaded = true;
        return new HttpResponse(new Uint8Array([137, 80, 78, 71]), { headers: { 'Content-Type': 'image/png' } });
    }));
    const { unmount } = renderPage(<QuestionDetailPage />, '/questions/:questionId', '/questions/q1');
    try {
        const user = userEvent.setup();
        await user.click(await screen.findByRole('button', { name: 'Предпросмотр' }));
        expect(await screen.findByRole('img', { name: 'image.png' })).toHaveAttribute('src', 'blob:preview');
        expect(screen.getByRole('status')).toHaveTextContent('Загружаем изображение');
        fireEvent.load(screen.getByRole('img', { name: 'image.png' }));
        expect(screen.queryByRole('status')).not.toBeInTheDocument();
        expect(screen.getByRole('dialog', { name: 'image.png' })).toBeInTheDocument();
        expect(downloaded).toBe(true);
        expect(screen.queryByLabelText('Вложения')).not.toBeInTheDocument();
        await user.click(screen.getByRole('button', { name: 'Закрыть' }));
        expect(revoke).toHaveBeenCalledWith('blob:preview');
    } finally {
        unmount();
        if (originalShowModal) Object.defineProperty(HTMLDialogElement.prototype, 'showModal', originalShowModal);
        else Reflect.deleteProperty(HTMLDialogElement.prototype, 'showModal');
        if (originalCreate) Object.defineProperty(URL, 'createObjectURL', originalCreate);
        else Reflect.deleteProperty(URL, 'createObjectURL');
        if (originalRevoke) Object.defineProperty(URL, 'revokeObjectURL', originalRevoke);
        else Reflect.deleteProperty(URL, 'revokeObjectURL');
    }
});

it('explains that the question was closed meanwhile and reloads its status', async () => {
    setSession();
    let reads = 0;
    const open = { id: 'q1', laboratoryTitle: null, description: 'Вопрос', status: 0, createdAtUtc: '2026-01-01', studentFullName: 'Иван', messages: [] };
    server.use(http.get(`${API}/public/api/v1/questions/q1`, () => { reads++; return HttpResponse.json(reads === 1 ? open : { ...open, status: 2 }); }),
        http.post(`${API}/public/api/v1/questions/q1/message`, () => HttpResponse.json(
            { code: 'question.closed', message: 'Вопрос уже закрыт', traceId: 't' }, { status: 409 })));
    renderPage(<QuestionDetailPage />, '/questions/:questionId', '/questions/q1');
    const user = userEvent.setup();
    await user.type(await screen.findByRole('textbox'), 'Ответ');
    await user.click(screen.getByRole('button', { name: /Отправить/ }));
    expect(await screen.findByText('Вопрос закрыт. Задайте новый, если нужно')).toBeInTheDocument();
    await waitFor(() => expect(reads).toBe(2));
});

it('retries loading the question after a server failure', async () => {
    setSession();
    let reads = 0;
    server.use(http.get(`${API}/public/api/v1/questions/q1`, () => ++reads === 1
        ? HttpResponse.json({ code: 'server.internal_error', message: 'x', traceId: 'tl' }, { status: 500 })
        : HttpResponse.json({ id: 'q1', laboratoryTitle: null, description: 'Загрузился', status: 0, createdAtUtc: '2026-01-01', studentFullName: 'Иван', messages: [] })));
    renderPage(<QuestionDetailPage />, '/questions/:questionId', '/questions/q1');
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Не удалось загрузить вопрос');
    expect(alert).toHaveTextContent('Код обращения: tl');
    await userEvent.setup().click(screen.getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByText('Загрузился')).toBeInTheDocument();
});

it('shows a missing question with a way back to the list', async () => {
    setSession();
    server.use(http.get(`${API}/public/api/v1/questions/q1`, () => HttpResponse.json(
        { code: 'question.not_found', message: 'Вопрос не найден', traceId: 't' }, { status: 404 })));
    renderPage(<QuestionDetailPage />, '/questions/:questionId', '/questions/q1');
    expect(await screen.findByRole('alert')).toHaveTextContent('Вопрос не найден или уже закрыт');
    await userEvent.setup().click(screen.getByRole('button', { name: 'К списку вопросов' }));
    expect(screen.getByLabelText('Current route')).toHaveTextContent('/questions');
});

it('shows the conversation skeleton under a working back button until the question arrives', async () => {
    setSession();
    let release!: () => void; const gate = new Promise<void>(resolve => { release = resolve; });
    const question = { id: 'q1', description: 'Как начать?', studentFullName: 'Иван', studentGroupName: 'РИ-1', laboratoryTitle: 'Сети', status: 0, createdAtUtc: '2026-01-01', messages: [] as object[] };
    server.use(http.get(`${API}/public/api/v1/questions/q1`, async () => { await gate; return HttpResponse.json(question); }));
    const { container } = renderPage(<QuestionDetailPage />, '/questions/:questionId', '/questions/q1');
    expect(screen.getByRole('button', { name: 'Назад к вопросам' })).toBeEnabled();
    const region = screen.getByRole('status', { name: 'Загрузка вопроса' });
    expect(region).toHaveAttribute('aria-busy', 'true');
    // Скелетон собран из разметки итогового экрана: карточка вопроса, сообщения и поле ответа
    expect(region.querySelector('.qst-question-card')).toBeInTheDocument();
    expect(region.querySelectorAll('.qst-msg')).toHaveLength(2);
    expect(region.querySelector('.qst-chat-bar')).toBeInTheDocument();
    await act(async () => release());
    expect(await screen.findByText('Как начать?')).toBeInTheDocument();
    expect(container.querySelector('[aria-busy="true"]')).not.toBeInTheDocument();
});

const linkedLab = { id: 'lab-7', title: 'SQL Workshop', block: 'Веб-безопасность', deadlineAtUtc: '2000-11-25T18:59:00Z',
    hasFlag: true, flagSubmitted: true, reportId: 'r-9', reportStatus: 1 };

it('shows the teacher the linked work with the author state and links to the work and the report (m15)', async () => {
    setSession('teacher');
    server.use(http.get(`${API}/public/api/v1/teacher/questions/q1`, () => HttpResponse.json({
        id: 'q1', description: 'Стенд сбрасывает соединение', studentFullName: 'Иван', studentGroupName: 'РИ-101',
        laboratoryId: 'lab-7', laboratoryTitle: 'SQL Workshop', laboratory: linkedLab, status: 0, createdAtUtc: '2026-01-01', messages: [],
    })));
    renderPage(<QuestionDetailPage />, '/questions/:questionId', '/questions/q1');

    const work = await screen.findByRole('region', { name: 'Работа' });
    expect(work).toHaveTextContent('SQL Workshop');
    expect(work).toHaveTextContent(/срок прошёл/);
    expect(work).toHaveTextContent('Флаг сдан');
    expect(work).toHaveTextContent('Отчёт на проверке');
    expect(screen.getByRole('link', { name: 'Открыть работу' })).toHaveAttribute('href', '/labs/lab-7');
    expect(screen.getByRole('link', { name: 'Открыть отчёт' })).toHaveAttribute('href', '/teacher/reports/r-9');
});

it('gives the student a link to the work but no teacher report link, and keeps old title-only questions readable', async () => {
    setSession('student');
    let linked = true;
    server.use(http.get(`${API}/public/api/v1/questions/q1`, () => HttpResponse.json({
        id: 'q1', description: 'Вопрос', studentFullName: 'Иван', studentGroupName: 'РИ-101', status: 0, createdAtUtc: '2026-01-01', messages: [],
        ...(linked ? { laboratoryId: 'lab-7', laboratoryTitle: 'SQL Workshop', laboratory: { ...linkedLab, reportId: null, reportStatus: null } }
            : { laboratoryId: null, laboratoryTitle: 'Старое название', laboratory: null }),
    })));
    const { unmount } = renderPage(<QuestionDetailPage />, '/questions/:questionId', '/questions/q1');
    expect(await screen.findByRole('link', { name: 'Открыть работу' })).toHaveAttribute('href', '/labs/lab-7');
    expect(screen.queryByRole('link', { name: 'Открыть отчёт' })).not.toBeInTheDocument();
    expect(screen.queryByText('Флаг сдан')).not.toBeInTheDocument();
    unmount();

    linked = false;
    renderPage(<QuestionDetailPage />, '/questions/:questionId', '/questions/q1');
    const work = await screen.findByRole('region', { name: 'Работа' });
    expect(work).toHaveTextContent('Старое название');
    expect(screen.queryByRole('link', { name: 'Открыть работу' })).not.toBeInTheDocument();
});

it('turns a link in a chat message into a safe link (ANNA-3)', async () => {
    setSession();
    server.use(http.get(`${API}/public/api/v1/questions/q1`, () => HttpResponse.json({
        id: 'q1', laboratoryTitle: null, description: 'Вопрос', status: 0, createdAtUtc: '2026-01-01', studentFullName: 'Иван',
        messages: [{ id: 'm1', senderFullName: 'Преподаватель', isFromTeacher: true, content: 'Посмотрите https://wiki.example.org/vpn', createdAtUtc: '2026-01-01' }],
    })));
    renderPage(<QuestionDetailPage />, '/questions/:questionId', '/questions/q1');
    const link = await screen.findByRole('link', { name: 'https://wiki.example.org/vpn' });
    expect(link).toHaveAttribute('target', '_blank');
    expect(link.getAttribute('rel')).toContain('noopener');
});

it.each(['student', 'teacher'])('offers the %s a next step in a closed question only when it can ask', async role => {
    setSession(role);
    const base = role === 'teacher' ? 'teacher/questions' : 'questions';
    server.use(http.get(`${API}/public/api/v1/${base}/q1`, () => HttpResponse.json({
        id: 'q1', laboratoryTitle: 'Сети', laboratoryId: 'lab-7', description: 'Вопрос', status: 2, createdAtUtc: '2026-01-01', studentFullName: 'Иван', messages: [],
    })));
    renderPage(<QuestionDetailPage />, '/questions/:questionId', '/questions/q1');
    expect(await screen.findByText('Вопрос закрыт — переписка завершена')).toBeInTheDocument();
    const next = screen.queryByRole('link', { name: 'Задать новый вопрос' });
    if (role === 'teacher') expect(next).toBeNull();
    else expect(next).toHaveAttribute('href', '/questions/new?labId=lab-7');
});
