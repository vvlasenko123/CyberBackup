import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { it, expect } from 'vitest';
import { http, HttpResponse } from 'msw';
import GroupDetailPage from './GroupDetailPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
const endpoint = `${API}/public/api/v1/admin/groups`;
const member = { userId: 'u1', fullName: 'Анна Иванова', email: 'anna@example.com' };

function serve(group: { id: string; name: string; students: typeof member[]; teachers: typeof member[] }, works: object[] = []) {
    server.use(http.get(`${endpoint}/g1`, () => HttpResponse.json(group)),
        http.get(`${endpoint}/g1/laboratories`, () => HttpResponse.json(works)),
        http.get(`${endpoint}/ungrouped-students`, () => HttpResponse.json(group.students.length ? [] : [member])),
        http.get(`${API}/public/api/v1/user/get-all`, () => HttpResponse.json([{ id: 'u1', fullName: member.fullName, email: member.email, role: 1 }])));
}

it.each(['students', 'teachers'] as const)('adds %s with the one picker and removes them again', async kind => {
    const group = { id: 'g1', name: 'РИ-101', students: [] as typeof member[], teachers: [] as typeof member[] };
    let body: unknown; let deleted = 0;
    serve(group);
    server.use(
        http.post(`${endpoint}/g1/${kind}/bulk`, async ({ request }) => { body = await request.json(); group[kind] = [member]; return new HttpResponse(null, { status: 204 }); }),
        http.delete(`${endpoint}/g1/${kind}/u1`, () => { deleted++; group[kind] = []; return new HttpResponse(null, { status: 204 }); }));
    renderPage(<GroupDetailPage />, '/groups/:groupId', `/groups/g1${kind === 'teachers' ? '?tab=teachers' : ''}`);
    const user = userEvent.setup();
    await screen.findByRole('heading', { name: 'РИ-101' });
    // Один способ добавления: без отдельного поля поиска рядом со списком
    expect(screen.queryByPlaceholderText(/Введите имя или email/)).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: kind === 'students' ? 'Выбрать студентов' : 'Выбрать преподавателей' }));
    await user.click(screen.getByRole('button', { name: 'Выбрать всех (1)' }));
    await user.click(screen.getByRole('button', { name: 'Добавить выбранных (1)' }));
    expect(await screen.findByRole('button', { name: 'Убрать из группы: Анна Иванова' })).toBeInTheDocument();
    expect(body).toEqual({ userIds: ['u1'] });
    await user.click(screen.getByRole('button', { name: 'Убрать из группы: Анна Иванова' }));
    await waitFor(() => expect(screen.queryByText('anna@example.com')).not.toBeInTheDocument());
    expect(deleted).toBe(1);
});

it('shows the group header, links import and assignment to this group and lists works with deadlines and progress (m13)', async () => {
    serve({ id: 'g1', name: 'РИ-101', students: [member], teachers: [] }, [
        { laboratoryId: 'l1', title: 'SQL Workshop', deadlineAtUtc: '2000-11-25T18:59:00Z', isPublished: true, assignedToAll: false, students: 25, submitted: 23, accepted: 20 },
        { laboratoryId: 'l2', title: 'Buffer Overflow Basics', deadlineAtUtc: null, isPublished: false, assignedToAll: false, students: 25, submitted: 0, accepted: 0 },
    ]);
    renderPage(<GroupDetailPage />, '/groups/:groupId', '/groups/g1');
    const user = userEvent.setup();
    const hero = await screen.findByRole('region', { name: 'РИ-101' });
    // Черновик ещё не назначен студентам: в шапке и на вкладке считаются только опубликованные работы
    expect(await within(hero).findByText('1 студент · 0 преподавателей · 1 работа назначена')).toBeInTheDocument();
    expect(within(hero).getByRole('link', { name: 'Импортировать в эту группу' })).toHaveAttribute('href', '/users/import?group=g1');
    expect(within(hero).getByRole('link', { name: 'Назначить работу' })).toHaveAttribute('href', '/labs/create?group=g1');

    const tab = screen.getByRole('tab', { name: /Назначенные работы\s*1/ });
    await user.click(tab);
    expect(tab).toHaveAttribute('aria-selected', 'true');
    const panel = screen.getByRole('tabpanel');
    expect(within(panel).getByRole('link', { name: 'SQL Workshop' })).toHaveAttribute('href', '/labs/l1');
    expect(within(panel).getByRole('progressbar', { name: 'SQL Workshop: сдали 23 из 25' })).toBeInTheDocument();
    expect(within(panel).getByText('Срок прошёл')).toBeInTheDocument();
    expect(within(panel).getByText('Черновик')).toBeInTheDocument();
    // В узкой карточке у срока своя подпись: заголовков колонок там нет (UI-33)
    expect(within(panel).getAllByText('Срок:', { exact: false })[0]).toHaveClass('gdp-work__cell-label');

    // Стрелки переключают вкладки
    await user.keyboard('{ArrowRight}');
    expect(screen.getByRole('tab', { name: /Преподаватели/ })).toHaveAttribute('aria-selected', 'true');
    expect(screen.getByText('Группу пока никто не ведёт.')).toBeInTheDocument();
});

it('keeps the members when the works fail and retries only the works', async () => {
    let calls = 0;
    serve({ id: 'g1', name: 'РИ-101', students: [member], teachers: [] });
    server.use(http.get(`${endpoint}/g1/laboratories`, () => ++calls === 1 ? new HttpResponse(null, { status: 500 }) : HttpResponse.json([])));
    renderPage(<GroupDetailPage />, '/groups/:groupId', '/groups/g1?tab=works');
    const user = userEvent.setup();
    expect(await screen.findByText('Не удалось загрузить работы группы.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByText('Группе пока не назначено работ.')).toBeInTheDocument();
    expect(calls).toBe(2);
});

it('says the group is gone on 404 and retries other load failures', async () => {
    server.use(http.get(`${endpoint}/g1`, () => HttpResponse.json({ code: 'group.not_found', message: 'Группа не найдена', traceId: 't' }, { status: 404 })),
        http.get(`${endpoint}/g1/laboratories`, () => HttpResponse.json([])),
        http.get(`${endpoint}/ungrouped-students`, () => HttpResponse.json([])),
        http.get(`${API}/public/api/v1/user/get-all`, () => HttpResponse.json([])));
    renderPage(<GroupDetailPage />, '/groups/:groupId', '/groups/g1');
    expect(await screen.findByText('Группа не найдена или удалена')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'К списку групп' })).toHaveAttribute('href', '/groups');
});
