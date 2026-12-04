import { act, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { it, expect } from 'vitest';
import { delay, http, HttpResponse } from 'msw';
import ForumPage from './ForumPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { setSession } from '../../test/helpers/session';

const TOPICS = `${API}/public/api/v1/forum/topics`;
const LABS = `${API}/public/api/v1/forum/laboratories`;

const topic = (over: Record<string, unknown> = {}) => ({
    id: 't1', title: 'Не работает UNION', excerpt: 'Что не так с запросом?', authorFullName: 'Анна Петрова', authorRole: 0,
    isMine: false, laboratoryId: 'l1', laboratoryTitle: 'SQL-инъекции', isSolved: false, isHidden: false, replyCount: 3,
    createdAtUtc: '2026-11-30T10:00:00Z', lastActivityAtUtc: '2026-11-30T12:00:00Z', ...over,
});
const page = (items: unknown[], totalCount = items.length, pageNo = 1) => ({ items, totalCount, page: pageNo, pageSize: 20 });
const labs = () => http.get(LABS, () => HttpResponse.json([{ id: 'l1', title: 'SQL-инъекции' }, { id: 'l2', title: 'XSS' }]));

it('shows a skeleton, then topics with states, roles, laboratory and reply count', async () => {
    setSession('student');
    server.use(labs(), http.get(TOPICS, async () => {
        await delay(30);
        return HttpResponse.json(page([
            topic(),
            topic({ id: 't2', title: 'Разбор XSS', authorRole: 1, isSolved: true, laboratoryTitle: null, replyCount: 1 }),
            topic({ id: 't3', title: 'Скрытая тема', isHidden: true, isMine: true, replyCount: 0 }),
        ]));
    }));
    renderPage(<ForumPage />, '/forum', '/forum');
    expect(screen.getByRole('status', { name: 'Загружаем темы' })).toBeInTheDocument();
    const list = await screen.findByRole('list', { name: 'Темы форума' });
    const items = within(list).getAllByRole('listitem');
    expect(items).toHaveLength(3);
    expect(within(items[0]).getByText('3 ответа')).toBeInTheDocument();
    expect(within(items[0]).getByText('SQL-инъекции')).toBeInTheDocument();
    expect(within(items[1]).getByText('Преподаватель')).toBeInTheDocument();
    expect(within(items[1]).getByText('Решено')).toBeInTheDocument();
    expect(within(items[1]).getByText('1 ответ')).toBeInTheDocument();
    expect(within(items[2]).getByText('Скрыта')).toBeInTheDocument();
    expect(within(items[2]).getByText('Вы')).toBeInTheDocument();
    expect(within(items[0]).getByRole('link', { name: 'Не работает UNION' })).toHaveAttribute('href', '/forum/t1');
});

it('sends filters to the server and keeps only the latest answer', async () => {
    setSession('teacher');
    const seen: URLSearchParams[] = [];
    server.use(labs(), http.get(TOPICS, async ({ request }) => {
        const params = new URL(request.url).searchParams; seen.push(params);
        if (params.get('status') === 'Solved' && !params.get('mine')) {
            await delay(200);
            return HttpResponse.json(page([topic({ id: 'old', title: 'Устаревший ответ' })]));
        }
        if (params.get('mine')) return HttpResponse.json(page([topic({ id: 'mine', title: 'Моя решённая тема', isSolved: true })]));
        return HttpResponse.json(page([topic()]));
    }));
    renderPage(<ForumPage />, '/forum', '/forum'); const user = userEvent.setup();
    await screen.findByText('Не работает UNION');

    await user.click(screen.getByRole('button', { name: 'Решённые' }));
    await user.click(screen.getByRole('button', { name: 'Мои темы' }));
    expect(await screen.findByText('Моя решённая тема')).toBeInTheDocument();
    await new Promise(r => setTimeout(r, 250));
    expect(screen.queryByText('Устаревший ответ')).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Мои темы' })).toHaveAttribute('aria-pressed', 'true');

    // Фильтр по работе — свой выпадающий список (UI-23), не системный select
    expect(document.querySelector('select')).toBeNull();
    await user.click(screen.getByRole('combobox', { name: 'Лабораторная' }));
    await user.click(await screen.findByRole('option', { name: 'XSS' }));
    await waitFor(() => expect(seen.at(-1)?.get('laboratoryId')).toBe('l2'));

    await user.type(screen.getByLabelText('Поиск по заголовку'), '100% union');
    await waitFor(() => expect(seen.at(-1)?.get('search')).toBe('100% union'));
    expect(seen.at(-1)?.get('status')).toBe('Solved');
    expect(seen.at(-1)?.get('mine')).toBe('true');
});

it('invites to start the first topic on an empty forum', async () => {
    setSession('student');
    server.use(labs(), http.get(TOPICS, () => HttpResponse.json(page([]))));
    renderPage(<ForumPage />, '/forum', '/forum');
    expect(await screen.findByRole('heading', { name: 'Здесь пока тихо' })).toBeInTheDocument();
    await userEvent.setup().click(screen.getAllByRole('button', { name: /Новая тема/ })[0]);
    expect(screen.getByLabelText('Current route')).toHaveTextContent('/forum/new');
});

it('offers to reset filters when nothing matches', async () => {
    setSession('student');
    server.use(labs(), http.get(TOPICS, ({ request }) =>
        HttpResponse.json(page(new URL(request.url).searchParams.get('search') ? [] : [topic()]))));
    renderPage(<ForumPage />, '/forum', '/forum?q=nothing');
    expect(await screen.findByText('Ничего не нашлось')).toBeInTheDocument();
    await userEvent.setup().click(screen.getByRole('button', { name: 'Сбросить фильтры' }));
    expect(await screen.findByText('Не работает UNION')).toBeInTheDocument();
    expect(screen.getByLabelText('Поиск по заголовку')).toHaveValue('');
});

it('explains a failed load and retries', async () => {
    setSession('admin');
    let fail = true;
    server.use(labs(), http.get(TOPICS, () => {
        if (fail) { fail = false; return HttpResponse.json({ code: 'server.internal_error', message: 'Внутренняя ошибка' }, { status: 500 }); }
        return HttpResponse.json(page([topic()]));
    }));
    renderPage(<ForumPage />, '/forum', '/forum'); const user = userEvent.setup();
    expect(await screen.findByRole('alert')).toHaveTextContent('Не удалось загрузить темы');
    await user.click(screen.getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByText('Не работает UNION')).toBeInTheDocument();
});

it('loads more topics and reports a failed next page without losing the list', async () => {
    setSession('student');
    let second = 0;
    server.use(labs(), http.get(TOPICS, ({ request }) => {
        const p = new URL(request.url).searchParams.get('page');
        if (p === '2' && ++second === 1) return HttpResponse.json({ code: 'server.internal_error', traceId: 'trace-more' }, { status: 500 });
        return HttpResponse.json(p === '2' ? page([topic({ id: 't2', title: 'Вторая страница' })], 2, 2) : page([topic()], 2));
    }));
    renderPage(<ForumPage />, '/forum', '/forum'); const user = userEvent.setup();
    await screen.findByText('Не работает UNION');
    await user.click(screen.getByRole('button', { name: 'Показать ещё' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('следующие темы');
    expect(screen.getByRole('alert')).toHaveTextContent('Код обращения: trace-more');
    expect(screen.getByText('Не работает UNION')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Показать ещё' }));
    expect(await screen.findByText('Вторая страница')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Показать ещё' })).not.toBeInTheDocument();
});

it('works without the laboratory filter when the list of works fails', async () => {
    setSession('student');
    server.use(http.get(LABS, () => HttpResponse.error()), http.get(TOPICS, () => HttpResponse.json(page([topic()]))));
    renderPage(<ForumPage />, '/forum', '/forum');
    expect(await screen.findByText(/фильтр по работе пока недоступен/)).toBeInTheDocument();
    expect(screen.queryByRole('combobox', { name: 'Лабораторная' })).not.toBeInTheDocument();
    expect(screen.getByText('Не работает UNION')).toBeInTheDocument();
});

it('keeps the toolbar in place while laboratories load and drops the busy state after the list', async () => {
    setSession('student');
    let releaseLabs!: () => void; const labsGate = new Promise<void>(resolve => { releaseLabs = resolve; });
    server.use(
        http.get(`${API}/public/api/v1/forum/laboratories`, async () => { await labsGate; return HttpResponse.json([{ id: 'lab-1', title: 'SQL-инъекции' }]); }),
        http.get(TOPICS, () => HttpResponse.json(page([topic()]))),
    );
    const { container } = renderPage(<ForumPage />, '/forum', '/forum');
    // Место фильтра по лабораторной занято заглушкой — фильтры не перескакивают на другую строку
    expect(container.querySelector('.forum-toolbar .forum-filter[aria-hidden="true"]')).toHaveTextContent('Все лабораторные');
    expect(await screen.findByRole('list', { name: 'Темы форума' })).toBeInTheDocument();
    expect(container.querySelector('[aria-busy="true"]')).not.toBeInTheDocument();
    await act(async () => releaseLabs());
    expect(await screen.findByRole('combobox', { name: 'Лабораторная' })).toBeInTheDocument();
    expect(container.querySelector('.forum-filter[aria-hidden="true"]')).not.toBeInTheDocument();
});
