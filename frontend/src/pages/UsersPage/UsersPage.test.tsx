import { screen, within, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { it, expect } from 'vitest';
import { http, HttpResponse } from 'msw';
import UsersPage from './UsersPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { student } from '../../test/fixtures';
const endpoint = `${API}/public/api/v1/user`;
const counts = { student: 18, teacher: 3, admin: 2 };
const paged = (items: object[], totalCount = items.length) => HttpResponse.json({ items, totalCount, page: 1, pageSize: 15, roleCounts: counts });
function setup() {
    server.use(http.get(`${endpoint}/get-all`, () => paged([student])),
        http.get(`${API}/public/api/v1/admin/groups`, () => HttpResponse.json([{ id: 'g1', name: 'РИ-1' }])));
}
it('creates a user with selected role and validates required fields', async () => {
    setup(); let body: unknown;
    server.use(http.post(`${endpoint}/create`, async ({ request }) => { body = await request.json(); return new HttpResponse(null, { status: 201 }); }));
    const { container } = renderPage(<UsersPage />); const user = userEvent.setup();
    await screen.findByText(student.email);
    await user.click(screen.getByRole('button', { name: 'Добавить пользователя' }));
    await user.click(screen.getByRole('button', { name: 'Создать' })); expect(body).toBeUndefined();
    const inputs = container.querySelectorAll<HTMLInputElement>('.users-modal input');
    await user.type(inputs[0], ' Анна '); await user.type(inputs[1], 'anna@example.com'); await user.type(inputs[2], 'secret');
    const modal = container.querySelector('.users-modal') as HTMLElement;
    // «Роль» — свой выпадающий список (UI-1), не системный select
    expect(modal.querySelector('select')).toBeNull();
    await user.click(within(modal).getByRole('combobox', { name: 'Роль' }));
    await user.click(within(modal).getByRole('option', { name: 'Преподаватель' }));
    expect(within(modal).getByRole('combobox', { name: 'Роль' })).toHaveTextContent('Преподаватель');
    await user.click(screen.getByRole('button', { name: 'Создать' }));
    await waitFor(() => expect(container.querySelector('.users-modal')).toBeNull());
    expect(body).toEqual({ fullName: 'Анна', email: 'anna@example.com', password: 'secret', role: 1 });
});
it.each([false, true])('edits a user with password reset=%s', async reset => {
    setup(); let body: unknown;
    server.use(http.get(`${endpoint}/get/user-1`, () => HttpResponse.json(student)),
        http.put(`${endpoint}/update/user-1`, async ({ request }) => { body = await request.json(); return new HttpResponse(null, { status: 204 }); }));
    renderPage(<UsersPage />); const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: `Изменить: ${student.fullName}` }));
    const name = await screen.findByDisplayValue(student.fullName);
    await user.clear(name); await user.type(name, 'Новое имя');
    if (reset) await user.type(screen.getByPlaceholderText('Оставьте пустым, чтобы не менять'), 'new-secret');
    await user.click(screen.getByRole('button', { name: 'Сохранить' }));
    await waitFor(() => expect(body).toMatchObject({ fullName: 'Новое имя', password: reset ? 'new-secret' : null, mustChangePassword: reset }));
    await waitFor(() => expect(screen.queryByDisplayValue('Новое имя')).not.toBeInTheDocument());
});
it('requires confirmation before deleting and preserves the row on failure', async () => {
    setup(); let calls = 0; let deleted = false;
    server.use(http.get(`${endpoint}/get-all`, () => paged(deleted ? [] : [student])),
        http.delete(`${endpoint}/delete/user-1`, () => {
            if (++calls === 1) return new HttpResponse(null, { status: 500 });
            deleted = true; return new HttpResponse(null, { status: 204 });
        }));
    renderPage(<UsersPage />); const user = userEvent.setup();
    // «Удалить» больше не стоит в строке: только в меню «⋯» и только через подтверждение
    await screen.findByText(student.email);
    expect(screen.queryByRole('button', { name: 'Удалить' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: `Действия: ${student.fullName}` }));
    await user.click(screen.getByRole('menuitem', { name: 'Удалить' }));
    await user.keyboard('{Escape}'); expect(calls).toBe(0);
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: `Действия: ${student.fullName}` }));
    await user.click(screen.getByRole('menuitem', { name: 'Удалить' }));
    const dialog = screen.getByRole('alertdialog', { name: 'Удалить пользователя?' });
    await user.click(within(dialog).getByRole('button', { name: 'Удалить' }));
    // Сбой виден в окне (без системного alert), строка остаётся
    expect(await within(dialog).findByRole('alert')).toHaveTextContent('Не удалось удалить пользователя');
    expect(screen.getByText(student.email)).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Удалить' }));
    await waitFor(() => expect(screen.queryByText(student.email)).not.toBeInTheDocument());
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
});
const many = (from: number, count: number) => Array.from({ length: count }, (_, i) => ({
    ...student, id: `user-${from + i}`, email: `u${from + i}@urfu.ru`, fullName: `Студент ${from + i}`,
}));
it('loads users page by page from the server with the total count', async () => {
    const requests: URLSearchParams[] = [];
    server.use(http.get(`${endpoint}/get-all`, ({ request }) => {
        const params = new URL(request.url).searchParams; requests.push(params);
        const page = Number(params.get('page'));
        return HttpResponse.json({ items: many((page - 1) * 15, page < 3 ? 15 : 5), totalCount: 35, page, pageSize: 15, roleCounts: counts });
    }), http.get(`${API}/public/api/v1/admin/groups`, () => HttpResponse.json([])));
    renderPage(<UsersPage />); const user = userEvent.setup();
    expect(await screen.findByText('u0@urfu.ru')).toBeInTheDocument();
    expect(screen.getByText('Показано 15 из 35')).toBeInTheDocument();
    expect(screen.getByText('Страница 1 из 3')).toBeInTheDocument();
    expect(requests[0].get('page')).toBe('1'); expect(requests[0].get('pageSize')).toBe('15'); expect(requests[0].has('search')).toBe(false);
    await user.click(screen.getByRole('button', { name: 'Следующая страница' }));
    expect(await screen.findByText('u15@urfu.ru')).toBeInTheDocument();
    expect(screen.queryByText('u0@urfu.ru')).not.toBeInTheDocument();
    expect(requests.at(-1)?.get('page')).toBe('2');
});
it('searches on the server after typing and starts from the first page', async () => {
    const requests: URLSearchParams[] = [];
    server.use(http.get(`${endpoint}/get-all`, ({ request }) => {
        const params = new URL(request.url).searchParams; requests.push(params);
        const found = params.get('search') === 'анна';
        return HttpResponse.json({ items: found ? [{ ...student, id: 'anna', email: 'anna@urfu.ru' }] : many(0, 15), totalCount: found ? 1 : 30, page: 1, pageSize: 15, roleCounts: counts });
    }), http.get(`${API}/public/api/v1/admin/groups`, () => HttpResponse.json([])));
    renderPage(<UsersPage />); const user = userEvent.setup();
    await screen.findByText('u0@urfu.ru');
    await user.click(screen.getByRole('button', { name: 'Следующая страница' }));
    await waitFor(() => expect(requests.at(-1)?.get('page')).toBe('2'));
    await user.type(screen.getByPlaceholderText('Имя или почта'), ' анна ');
    expect(await screen.findByText('anna@urfu.ru')).toBeInTheDocument();
    const last = requests.at(-1)!;
    expect(last.get('search')).toBe('анна'); expect(last.get('page')).toBe('1');
    expect(requests.filter(x => x.has('search')).length).toBe(1);
});
it('shows a load error with retry instead of an empty list', async () => {
    let fail = true;
    server.use(http.get(`${endpoint}/get-all`, () => fail ? new HttpResponse(null, { status: 500 }) : paged([student])),
        http.get(`${API}/public/api/v1/admin/groups`, () => HttpResponse.json([])));
    renderPage(<UsersPage />); const user = userEvent.setup();
    expect(await screen.findByRole('alert')).toHaveTextContent('Не удалось загрузить пользователей');
    expect(screen.queryByText(/Пользователей пока нет/)).not.toBeInTheDocument();
    fail = false;
    await user.click(screen.getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByText(student.email)).toBeInTheDocument();
});

it('filters by role tab and group through the address, shows tab counts, groups and the blocked state (m07)', async () => {
    const requests: URLSearchParams[] = [];
    server.use(http.get(`${endpoint}/get-all`, ({ request }) => {
        const params = new URL(request.url).searchParams; requests.push(params);
        return paged([
            { ...student, groupNames: ['РИ-101'] },
            { ...student, id: 'user-2', fullName: 'Ольга Соколова', email: 'olga@urfu.me', isActive: false, groupNames: [] },
            { ...student, id: 'user-3', fullName: 'Ирина Смирнова', email: 't@urfu.ru', role: 1, groupNames: ['РИ-101', 'РИ-102'] },
        ]);
    }), http.get(`${API}/public/api/v1/admin/groups`, () => HttpResponse.json([{ id: 'g1', name: 'РИ-101' }])));
    renderPage(<UsersPage />, '/users', '/users?role=teacher');
    const user = userEvent.setup();
    await screen.findByText(student.email);
    expect(requests[0].get('role')).toBe('teacher');
    const tabs = screen.getByRole('group', { name: 'Роль' });
    expect(within(tabs).getByRole('button', { name: /Все\s*23/ })).toHaveAttribute('aria-pressed', 'false');
    expect(within(tabs).getByRole('button', { name: /Преподаватели\s*3/ })).toHaveAttribute('aria-pressed', 'true');
    expect(screen.getByText('РИ-101, РИ-102')).toBeInTheDocument();
    expect(screen.getByText('Заблокирован')).toBeInTheDocument();

    await user.click(within(tabs).getByRole('button', { name: /Студенты/ }));
    await waitFor(() => expect(requests.at(-1)?.get('role')).toBe('student'));
    await user.click(screen.getByRole('combobox', { name: 'Группа' }));
    await user.click(await screen.findByRole('option', { name: 'РИ-101' }));
    await waitFor(() => expect(requests.at(-1)?.get('groupId')).toBe('g1'));
    expect(requests.at(-1)?.get('role')).toBe('student');
    // Импорт из отфильтрованного списка сразу выбирает группу
    expect(screen.getByRole('link', { name: 'Импорт студентов' })).toHaveAttribute('href', '/users/import?group=g1');
});

it('blocks a user and sends a reset link only after confirmation from the row menu', async () => {
    setup();
    let update: unknown; let forgot: unknown;
    server.use(http.put(`${endpoint}/update/user-1`, async ({ request }) => { update = await request.json(); return new HttpResponse(null, { status: 204 }); }),
        http.post(`${API}/public/auth/password/forgot`, async ({ request }) => { forgot = await request.json(); return HttpResponse.json({ message: 'ok' }, { status: 202 }); }));
    renderPage(<UsersPage />); const user = userEvent.setup();
    await screen.findByText(student.email);

    await user.click(screen.getByRole('button', { name: `Действия: ${student.fullName}` }));
    expect(screen.getByRole('menu')).toBeInTheDocument();
    await user.keyboard('{Escape}');
    expect(screen.queryByRole('menu')).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: `Действия: ${student.fullName}` })).toHaveFocus();

    await user.click(screen.getByRole('button', { name: `Действия: ${student.fullName}` }));
    await user.click(screen.getByRole('menuitem', { name: 'Заблокировать' }));
    expect(update).toBeUndefined();
    const block = screen.getByRole('alertdialog', { name: 'Заблокировать пользователя?' });
    await user.click(within(block).getByRole('button', { name: 'Заблокировать' }));
    await waitFor(() => expect(update).toMatchObject({ isActive: false, password: null, fullName: student.fullName }));

    await user.click(await screen.findByRole('button', { name: `Действия: ${student.fullName}` }));
    await user.click(screen.getByRole('menuitem', { name: 'Отправить ссылку для сброса пароля' }));
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Отправить' }));
    expect(await screen.findByRole('status')).toHaveTextContent(`Ссылка для сброса пароля отправлена на ${student.email}`);
    expect(forgot).toEqual({ email: student.email });
});

it('offers to reset filters when nothing matches', async () => {
    server.use(http.get(`${endpoint}/get-all`, ({ request }) => new URL(request.url).searchParams.has('search') ? paged([]) : paged([student])),
        http.get(`${API}/public/api/v1/admin/groups`, () => HttpResponse.json([])));
    renderPage(<UsersPage />, '/users', '/users?q=никто');
    expect(await screen.findByText('Никого не нашли. Измените поиск или фильтры.')).toBeInTheDocument();
    await userEvent.setup().click(screen.getByRole('button', { name: 'Сбросить фильтры' }));
    expect(await screen.findByText(student.email)).toBeInTheDocument();
});

it.each([
    [0, 'Отчёты, оценки и вопросы студента удалятся', 'Созданные им работы'],
    [1, 'Созданные им работы останутся без автора', 'Отчёты, оценки и вопросы студента'],
    [2, 'Новости и события календаря, которые он создал, удалятся', 'Отчёты, оценки и вопросы студента'],
])('explains what deleting a user with role %i removes (UI-36)', async (role, expected, absent) => {
    server.use(http.get(`${endpoint}/get-all`, () => paged([{ ...student, role }])),
        http.get(`${API}/public/api/v1/admin/groups`, () => HttpResponse.json([])));
    renderPage(<UsersPage />); const user = userEvent.setup();
    await screen.findByText(student.email);
    await user.click(screen.getByRole('button', { name: `Действия: ${student.fullName}` }));
    await user.click(screen.getByRole('menuitem', { name: 'Удалить' }));
    const dialog = screen.getByRole('alertdialog', { name: 'Удалить пользователя?' });
    expect(dialog).toHaveTextContent(expected);
    expect(dialog).not.toHaveTextContent(absent);
    expect(dialog).toHaveTextContent('Отменить удаление нельзя');
});
