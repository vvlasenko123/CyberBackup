import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeAll, beforeEach, expect, it, vi } from 'vitest';
import { http, HttpResponse } from 'msw';
import QuestionDetailPage from './QuestionDetailPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { setSession } from '../../test/helpers/session';

// Ленивый чанк просмотрщика грузится заранее: в полном параллельном прогоне первая загрузка модуля бывает дольше таймаута findBy
beforeAll(async () => { await import('../../components/ReportPreview/ReportViewer'); });

beforeEach(() => {
    HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', ''); };
});

const question = (messages: object[] = [], status = 0) => ({
    id: 'q1', description: 'Вопрос', studentFullName: 'Иван', studentGroupName: 'РИ-1', laboratoryTitle: null,
    status, createdAtUtc: '2026-01-01T10:00:00Z', messages,
});
const pdfMessage = { id: 'm1', senderFullName: 'Иван', isFromTeacher: false, content: '', createdAtUtc: '2026-01-01T10:00:00Z',
    attachments: [{ id: 'a1', fileName: 'Отчёт.pdf', contentType: 'application/pdf', sizeBytes: 2048 }] };

it('sends attachments with one idempotency key per draft and repeats it on retry', async () => {
    setSession('student');
    const keys: (string | null)[] = [];
    let calls = 0;
    server.use(http.get(`${API}/public/api/v1/questions/q1`, () => HttpResponse.json(question())),
        http.post(`${API}/public/api/v1/questions/q1/message/attachments`, ({ request }) => {
            keys.push(request.headers.get('Idempotency-Key'));
            return ++calls === 1 ? HttpResponse.error() : new HttpResponse(null, { status: 200 });
        }),
        http.post(`${API}/public/api/v1/questions/q1/message`, ({ request }) => {
            keys.push(request.headers.get('Idempotency-Key'));
            return new HttpResponse(null, { status: 200 });
        }));
    renderPage(<QuestionDetailPage />, '/questions/:questionId', '/questions/q1');
    const user = userEvent.setup();
    await user.upload(await screen.findByLabelText('Вложения'), new File(['%PDF'], 'a.pdf'));
    await user.click(screen.getByRole('button', { name: 'Отправить' }));
    expect(await screen.findByText('Нет связи с сервером. Проверьте интернет и повторите')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Отправить' }));
    await waitFor(() => expect(keys).toHaveLength(2));
    expect(keys[0]).toMatch(/^[\w-]{8,64}$/);
    expect(keys[1]).toBe(keys[0]);

    await user.type(screen.getByRole('textbox'), 'Ещё вопрос');
    await user.click(screen.getByRole('button', { name: 'Отправить' }));
    await waitFor(() => expect(keys).toHaveLength(3));
    expect(keys[2]).not.toBe(keys[0]);
});

it('attaches dropped files, shows their type and size and names the rejected ones', async () => {
    setSession('teacher');
    server.use(http.get(`${API}/public/api/v1/teacher/questions/q1`, () => HttpResponse.json(question())));
    const { container } = renderPage(<QuestionDetailPage />, '/questions/:questionId', '/questions/q1');
    const bar = (await screen.findByRole('textbox')).closest('form')!;
    const drop = (files: File[]) => {
        fireEvent.dragEnter(bar, { dataTransfer: { types: ['Files'], files } });
        expect(container.querySelector('.qst-drop-overlay')).toHaveTextContent('Отпустите, чтобы прикрепить файлы');
        fireEvent.drop(bar, { dataTransfer: { types: ['Files'], files } });
    };
    drop([new File(['%PDF-1.7'], 'Методичка.pdf'), new File(['GIF89a'], 'схема.gif')]);
    const list = screen.getByRole('list', { name: 'Прикреплённые файлы' });
    // Длинное имя обрезается многоточием, полное — в подсказке (UI-24)
    expect(within(list).getByText('Методичка.pdf')).toHaveAttribute('title', 'Методичка.pdf');
    expect(list.querySelector('.file-type-icon--image')).toHaveTextContent('IMG');
    expect(within(list).getByText('8 Б')).toBeInTheDocument();
    expect(container.querySelector('.qst-drop-overlay')).toBeNull();

    drop([new File(['x'], 'virus.exe'), new File(['%PDF'], 'ok.pdf')]);
    expect(screen.getByText(/Не подошли: virus\.exe/)).toBeInTheDocument();
    expect(within(list).queryByText('ok.pdf')).not.toBeInTheDocument();
});

it('previews a PDF attachment in the shared viewer and returns to the chat', async () => {
    setSession('teacher');
    let auth: string | null = null;
    server.use(http.get(`${API}/public/api/v1/teacher/questions/q1`, () => HttpResponse.json(question([pdfMessage]))),
        http.get(`${API}/public/api/v1/teacher/questions/q1/attachments/a1`, ({ request }) => {
            auth = request.headers.get('Authorization');
            return new HttpResponse('%PDF-1.7');
        }));
    vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:attachment');
    vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => { });
    renderPage(<QuestionDetailPage />, '/questions/:questionId', '/questions/q1');
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: 'Предпросмотр' }));
    const dialog = await screen.findByRole('dialog', { name: 'Отчёт.pdf' });
    expect(await within(dialog).findByTitle('Предпросмотр: Отчёт.pdf')).toHaveAttribute('src', 'blob:attachment#toolbar=0&navpanes=0');
    expect(auth).toMatch(/^Bearer /);
    await user.click(within(dialog).getByRole('button', { name: 'Закрыть' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.getByRole('textbox')).toBeInTheDocument();
});

it('shows the reason when an attachment cannot be read and stays in the chat', async () => {
    setSession('student');
    server.use(http.get(`${API}/public/api/v1/questions/q1`, () => HttpResponse.json(question([pdfMessage]))),
        http.get(`${API}/public/api/v1/questions/q1/attachments/a1`, () => HttpResponse.json(
            { code: 'question.attachment_not_found', message: 'Вложение не найдено', traceId: 't' }, { status: 404 })));
    renderPage(<QuestionDetailPage />, '/questions/:questionId', '/questions/q1');
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: 'Скачать Отчёт.pdf' }));
    expect(await screen.findByText('Вложение не найдено')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Предпросмотр' }));
    expect(await within(screen.getByRole('dialog')).findByText(/Файл не найден или недоступен/)).toBeInTheDocument();
});

it('keeps attachments readable but offers no new attachments in a closed question', async () => {
    setSession('student');
    server.use(http.get(`${API}/public/api/v1/questions/q1`, () => HttpResponse.json(question([pdfMessage], 2))));
    renderPage(<QuestionDetailPage />, '/questions/:questionId', '/questions/q1');
    expect(await screen.findByRole('button', { name: 'Скачать Отчёт.pdf' })).toBeInTheDocument();
    expect(screen.queryByLabelText('Вложения')).not.toBeInTheDocument();
    expect(screen.getByText('Вопрос закрыт — переписка завершена')).toBeInTheDocument();
});

it('explains a server refusal of the attachment type', async () => {
    setSession('student');
    server.use(http.get(`${API}/public/api/v1/questions/q1`, () => HttpResponse.json(question())),
        http.post(`${API}/public/api/v1/questions/q1/message/attachments`, () => HttpResponse.json(
            { code: 'question.invalid_file', message: 'Содержимое файла не соответствует его формату', traceId: 't' }, { status: 400 })));
    renderPage(<QuestionDetailPage />, '/questions/:questionId', '/questions/q1');
    const user = userEvent.setup();
    await user.upload(await screen.findByLabelText('Вложения'), new File(['not a png'], 'fake.png'));
    await user.click(screen.getByRole('button', { name: 'Отправить' }));
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Содержимое файла не соответствует его формату');
    // CB-9: код обращения виден рядом с ошибкой отправки
    expect(alert).toHaveTextContent('Код обращения: t');
    expect(screen.getByRole('button', { name: 'Удалить fake.png' })).toBeInTheDocument();
});
