import { screen, within, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { it, expect, vi, beforeEach } from 'vitest';
import { http, HttpResponse } from 'msw';
import UsersImportPage from './UsersImportPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';

const endpoint = `${API}/public/api/v1/user`;
const rtf = () => new File(['{rtf data}'], 'students_RI-103.rtf', { type: 'application/rtf' });
const preview = {
    rows: [
        { row: 1, personalNumber: '1111111', fullName: 'Абрамов Кирилл Олегович', email: '1111111@urfu.ru', status: 'ready', message: null, takenBy: null },
        { row: 2, personalNumber: '2222222', fullName: 'Гусева Полина Игоревна', email: '2222222@urfu.ru', status: 'taken', message: 'Пользователь с такой почтой уже существует', takenBy: 'Анна Иванова' },
        { row: 3, personalNumber: '3333333', fullName: 'Белова Арина', email: '3333333@urfu.ru', status: 'ready', message: null, takenBy: null },
    ],
    ready: 2, skipped: 1,
};

beforeEach(() => {
    HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', ''); };
    server.use(http.get(`${API}/public/api/v1/admin/groups`, () => HttpResponse.json([{ id: 'g3', name: 'РИ-103' }])));
});

it('checks the file first, creates nothing until confirmed, then shows passwords once with CSV (m08)', async () => {
    const calls: string[] = []; let sentGroup: FormDataEntryValue | null = null; let previewName = '';
    server.use(
        http.post(`${endpoint}/bulk-import/preview`, async ({ request }) => {
            calls.push('preview'); previewName = ((await request.formData()).get('file') as File).name;
            return HttpResponse.json(preview);
        }),
        http.post(`${endpoint}/bulk-import`, async ({ request }) => {
            calls.push('import'); sentGroup = (await request.formData()).get('groupId');
            return HttpResponse.json({ imported: [
                { fullName: 'Абрамов Кирилл Олегович', email: '1111111@urfu.ru', success: true, password: 'Tmp-1' },
                { fullName: 'Белова Арина', email: '3333333@urfu.ru', success: true, password: '=HYPERLINK(1)' },
                { fullName: 'Гусева Полина Игоревна', email: '2222222@urfu.ru', success: false, error: { code: 'user.email_taken', message: 'Пользователь с такой почтой уже существует' } },
            ] });
        }));
    let csv = '';
    vi.spyOn(URL, 'createObjectURL').mockImplementation(blob => { void (blob as Blob).text().then(text => { csv = text; }); return 'blob:csv'; });
    vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => { });
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => { });

    const { container } = renderPage(<UsersImportPage />, '/users/import', '/users/import?group=g3');
    const user = userEvent.setup();
    expect(await screen.findByRole('heading', { name: 'Импорт студентов в группу РИ-103' })).toBeInTheDocument();
    await user.upload(screen.getByLabelText('Файл со списком группы'), rtf());

    // Шаг «Проверить»: сначала показываются строки с ошибками
    const table = await screen.findByRole('region', { name: 'Что будет создано' });
    expect(previewName).toBe('students_RI-103.rtf');
    expect(within(table).getByText('Почта занята: Анна Иванова')).toBeInTheDocument();
    expect(within(table).queryByText('Абрамов Кирилл Олегович')).not.toBeInTheDocument();
    await user.click(within(table).getByRole('button', { name: /Все/ }));
    expect(within(table).getAllByText('Будет создан')).toHaveLength(2);
    expect(container.querySelector('[aria-current="step"]')).toHaveTextContent('Проверить');
    expect(calls).toEqual(['preview']);

    await user.click(screen.getByRole('button', { name: 'Создать 2 студентов' }));
    const dialog = screen.getByRole('alertdialog', { name: 'Создать студентов?' });
    expect(dialog).toHaveTextContent('в группе РИ-103');
    await user.click(within(dialog).getByRole('button', { name: 'Отмена' }));
    expect(calls).toEqual(['preview']);
    await user.click(screen.getByRole('button', { name: 'Создать 2 студентов' }));
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Создать 2 студентов' }));

    expect(await screen.findByRole('heading', { name: 'Создано 2, не создано 1' })).toBeInTheDocument();
    expect(sentGroup).toBe('g3');
    expect(screen.getByText('Tmp-1')).toBeInTheDocument();
    expect(screen.getByText(/Гусева Полина Игоревна — 2222222@urfu.ru: Пользователь с такой почтой уже существует/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Скачать CSV' }));
    expect(click).toHaveBeenCalled();
    await waitFor(() => expect(csv).toContain('"Абрамов Кирилл Олегович";"1111111@urfu.ru";"Tmp-1"'));
    // Формула из ячейки не исполнится в Excel
    expect(csv).not.toContain(';"=HYPERLINK');
    expect(csv).not.toContain('Гусева');
});

it('explains a file it cannot read and retries the same file', async () => {
    let calls = 0;
    server.use(http.post(`${endpoint}/bulk-import/preview`, () => ++calls === 1
        ? HttpResponse.json({ code: 'user_import.no_students', message: 'Не удалось распознать студентов в файле', traceId: 't1' }, { status: 400 })
        : HttpResponse.json(preview)));
    renderPage(<UsersImportPage />, '/users/import', '/users/import');
    const user = userEvent.setup();
    await user.upload(screen.getByLabelText('Файл со списком группы'), rtf());
    expect(await screen.findByRole('alert')).toHaveTextContent('Не удалось распознать студентов в файле');
    await user.click(screen.getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByRole('region', { name: 'Что будет создано' })).toBeInTheDocument();
    expect(calls).toBe(2);
});

it('does not offer to create when every row has an error and keeps the file after a failed import', async () => {
    server.use(http.post(`${endpoint}/bulk-import/preview`, () => HttpResponse.json({ rows: [preview.rows[1]], ready: 0, skipped: 1 })));
    renderPage(<UsersImportPage />, '/users/import', '/users/import');
    const user = userEvent.setup();
    await user.upload(screen.getByLabelText('Файл со списком группы'), rtf());
    expect(await screen.findByRole('button', { name: 'Создавать некого: все строки с ошибками' })).toBeDisabled();
    await user.click(screen.getByRole('button', { name: 'Назад к файлу' }));
    expect(screen.getByRole('button', { name: 'Выбрать RTF-файл' })).toBeInTheDocument();
});

it('keeps the check result when creating fails and shows the error in the dialog', async () => {
    server.use(http.post(`${endpoint}/bulk-import/preview`, () => HttpResponse.json(preview)),
        http.post(`${endpoint}/bulk-import`, () => HttpResponse.json({ code: 'group.not_found', message: 'Группа не найдена', traceId: 't2' }, { status: 404 })));
    renderPage(<UsersImportPage />, '/users/import', '/users/import');
    const user = userEvent.setup();
    await user.upload(screen.getByLabelText('Файл со списком группы'), rtf());
    await user.click(await screen.findByRole('button', { name: 'Создать 2 студентов' }));
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Создать 2 студентов' }));
    expect(await within(screen.getByRole('alertdialog')).findByRole('alert')).toHaveTextContent('Код обращения: t2');
    expect(screen.getByRole('region', { name: 'Что будет создано' })).toBeInTheDocument();
});
