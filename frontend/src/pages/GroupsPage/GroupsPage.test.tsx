import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { it, expect } from 'vitest';
import { http, HttpResponse } from 'msw';
import GroupsPage from './GroupsPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
const endpoint = `${API}/public/api/v1/admin/groups`;
it('creates, renames and deletes a group, respecting cancellation', async () => {
    let groups: object[] = []; const bodies: unknown[] = []; let deletes = 0;
    server.use(http.get(endpoint, () => HttpResponse.json({ items: groups, totalCount: groups.length, page: 1, pageSize: 30 })),
        http.post(endpoint, async ({ request }) => { bodies.push(await request.json()); groups = [{ id: 'g1', name: 'РИ-1', studentCount: 0, teacherCount: 0 }]; return new HttpResponse(null, { status: 201 }); }),
        http.put(`${endpoint}/g1`, async ({ request }) => { bodies.push(await request.json()); return new HttpResponse(null, { status: 204 }); }),
        http.delete(`${endpoint}/g1`, () => { deletes++; return new HttpResponse(null, { status: 204 }); }));
    renderPage(<GroupsPage />);
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: '+ Создать группу' }));
    expect(screen.getByRole('button', { name: 'Создать' })).toBeDisabled();
    // CB-4: окно создания — диалог с именем, поле подписано
    expect(screen.getByRole('dialog', { name: 'Новая группа' })).toBeInTheDocument();
    await user.type(screen.getByRole('textbox', { name: 'Название группы' }), ' РИ-1 ');
    await user.click(screen.getByRole('button', { name: 'Создать' }));
    await user.click(await screen.findByRole('button', { name: 'Переименовать' }));
    await user.clear(screen.getByRole('textbox')); await user.type(screen.getByRole('textbox'), 'РИ-2{Enter}');
    expect(await screen.findByText('РИ-2')).toBeInTheDocument();
    // Подтверждение — общий диалог: «Отмена» ничего не удаляет, фокус по умолчанию на ней
    await user.click(screen.getByRole('button', { name: 'Удалить' }));
    const dialog = screen.getByRole('alertdialog', { name: 'Удалить группу?' });
    expect(within(dialog).getByRole('button', { name: 'Отмена' })).toHaveFocus();
    await user.click(within(dialog).getByRole('button', { name: 'Отмена' })); expect(deletes).toBe(0);
    await user.click(screen.getByRole('button', { name: 'Удалить' }));
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Удалить' }));
    expect(await screen.findByText('Групп ещё нет. Создайте первую группу.')).toBeInTheDocument();
    expect(bodies).toEqual([{ name: 'РИ-1' }, { name: 'РИ-2' }]); expect(deletes).toBe(1);
});
it('shows creation failure without losing entered name', async () => {
    server.use(http.get(endpoint, () => HttpResponse.json({ items: [], totalCount: 0, page: 1, pageSize: 30 })), http.post(endpoint, () => HttpResponse.error()));
    renderPage(<GroupsPage />); const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: '+ Создать группу' }));
    await user.type(screen.getByRole('textbox'), 'РИ-1{Enter}');
    expect(await screen.findByText('Не удалось создать группу')).toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole('button', { name: 'Создать' })).toBeEnabled());
    expect(screen.getByRole('textbox')).toHaveValue('РИ-1');
});

const group = (i: number) => ({ id: `g${i}`, name: `ГР-${String(i).padStart(3, '0')}`, studentCount: i, teacherCount: 1 });
it('loads groups page by page with a show more button', async () => {
    const pages: string[] = [];
    server.use(http.get(endpoint, ({ request }) => {
        const params = new URL(request.url).searchParams; const page = Number(params.get('page'));
        pages.push(`${page}:${params.get('pageSize')}`);
        const items = Array.from({ length: page === 1 ? 30 : 5 }, (_, i) => group((page - 1) * 30 + i));
        return HttpResponse.json({ items, totalCount: 35, page, pageSize: 30 });
    }));
    renderPage(<GroupsPage />); const user = userEvent.setup();
    expect(await screen.findByText('ГР-000')).toBeInTheDocument();
    expect(screen.getByText('Показано 30 из 35')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Показать ещё' }));
    expect(await screen.findByText('ГР-034')).toBeInTheDocument();
    expect(screen.getByText('ГР-000')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Показать ещё' })).not.toBeInTheDocument();
    expect(pages).toEqual(['1:30', '2:30']);
});
it('shows a load error with retry and keeps loaded groups when the next page fails', async () => {
    let failFirst = true; let failNext = true;
    server.use(http.get(endpoint, ({ request }) => {
        const page = Number(new URL(request.url).searchParams.get('page'));
        if (failFirst) return new HttpResponse(null, { status: 500 });
        if (page === 2 && failNext) return new HttpResponse(null, { status: 503 });
        return HttpResponse.json({ items: page === 1 ? [group(1)] : [group(2)], totalCount: 2, page, pageSize: 30 });
    }));
    renderPage(<GroupsPage />); const user = userEvent.setup();
    expect(await screen.findByRole('alert')).toHaveTextContent('Не удалось загрузить группы');
    expect(screen.queryByText('Групп ещё нет. Создайте первую группу.')).not.toBeInTheDocument();
    failFirst = false;
    await user.click(screen.getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByText('ГР-001')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Показать ещё' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Не удалось загрузить следующие группы');
    expect(screen.getByText('ГР-001')).toBeInTheDocument();
    failNext = false;
    await user.click(screen.getByRole('button', { name: 'Показать ещё' }));
    expect(await screen.findByText('ГР-002')).toBeInTheDocument();
});

it('opens a group from its name link, so the row also works from the keyboard', async () => {
    server.use(http.get(endpoint, () => HttpResponse.json({ items: [group(7)], totalCount: 1, page: 1, pageSize: 30 })));
    renderPage(<GroupsPage />);
    const link = await screen.findByRole('link', { name: 'ГР-007' });
    await userEvent.setup().click(link);
    expect(screen.getByLabelText('Current route')).toHaveTextContent(`/groups/${group(7).id}`);
});
