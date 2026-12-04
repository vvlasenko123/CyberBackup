import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { it, expect } from 'vitest';
import { delay, http, HttpResponse } from 'msw';
import ForumTopicPage from './ForumTopicPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { setSession } from '../../test/helpers/session';

const BASE = `${API}/public/api/v1/forum`;

const reply = (over: Record<string, unknown> = {}) => ({
    id: 'r1', authorFullName: 'Борис Иванов', authorRole: 0, isMine: false, body: 'Проверь кавычки', isSpoiler: false,
    spoilerLocked: false, isHidden: false, isAccepted: false, createdAtUtc: '2026-11-30T12:00:00Z', ...over,
});
const detail = (over: Record<string, unknown> = {}) => ({
    id: 't1', title: 'Не работает UNION', excerpt: '', body: 'Ссылка: https://example.com/a <b>не html</b>',
    authorFullName: 'Анна Петрова', authorRole: 0, isMine: false, laboratoryId: 'l1', laboratoryTitle: 'SQL-инъекции',
    isSolved: false, isHidden: false, replyCount: 1, createdAtUtc: '2026-11-30T10:00:00Z', lastActivityAtUtc: '2026-11-30T12:00:00Z',
    acceptedReplyId: null, spoilersUnlocked: false, canReply: true, canAccept: false, canModerate: false, acceptedReply: null, ...over,
});
const page = (items: unknown[], totalCount = items.length, pageNo = 1) => ({ items, totalCount, page: pageNo, pageSize: 20 });

function serve(topic: () => Record<string, unknown>, replies: (pageNo: string) => Record<string, unknown>) {
    server.use(
        http.get(`${BASE}/topics/t1`, () => HttpResponse.json(topic())),
        http.get(`${BASE}/topics/t1/replies`, ({ request }) => HttpResponse.json(replies(new URL(request.url).searchParams.get('page') ?? '1'))),
    );
}

const open = () => renderPage(<ForumTopicPage />, '/forum/:topicId', '/forum/t1');

it('shows the topic safely with spoiler, hidden and accepted replies for a student', async () => {
    setSession('student');
    serve(() => detail({ isSolved: true, acceptedReply: reply({ id: 'r9', body: 'Нужен ORDER BY', isAccepted: true }) }), () => page([
        reply({ id: 'r2', isSpoiler: true, spoilerLocked: true, body: null }),
        reply({ id: 'r3', isHidden: true, body: null }),
        reply({ id: 'r9', body: 'Нужен ORDER BY', isAccepted: true, authorRole: 1 }),
    ]));
    const { container } = open();
    expect(screen.getByRole('status', { name: 'Загружаем тему' })).toBeInTheDocument();
    expect(await screen.findByRole('heading', { name: 'Не работает UNION' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'https://example.com/a' })).toHaveAttribute('rel', 'noopener noreferrer nofollow ugc');
    expect(container.querySelector('b')).toBeNull();
    expect(screen.getByText(/откроется после сдачи флага/)).toBeInTheDocument();
    expect(screen.getByText('Ответ скрыт модератором.')).toBeInTheDocument();
    expect(within(screen.getByRole('region', { name: 'Решение' })).getByText('Нужен ORDER BY')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Отметить решением/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Скрыть' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Удалить' })).not.toBeInTheDocument();
});

it('lets the topic author mark and unmark the solution', async () => {
    setSession('student');
    let accepted: string | null = null; let body: unknown;
    serve(() => detail({ isMine: true, canAccept: true, isSolved: accepted !== null }),
        () => page([reply({ isAccepted: accepted === 'r1' })]));
    server.use(http.put(`${BASE}/topics/t1/accepted-reply`, async ({ request }) => {
        body = await request.json(); accepted = (body as { replyId: string | null }).replyId;
        return new HttpResponse(null, { status: 204 });
    }));
    open(); const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: /Отметить решением/ }));
    expect(await screen.findByRole('button', { name: 'Снять отметку' })).toBeInTheDocument();
    expect(body).toEqual({ replyId: 'r1' });
    await user.click(screen.getByRole('button', { name: 'Снять отметку' }));
    expect(await screen.findByRole('button', { name: /Отметить решением/ })).toBeInTheDocument();
    expect(body).toEqual({ replyId: null });
});

it('shows the server reason when marking the solution is forbidden', async () => {
    setSession('student');
    serve(() => detail({ canAccept: true }), () => page([reply()]));
    server.use(http.put(`${BASE}/topics/t1/accepted-reply`, () =>
        HttpResponse.json({ code: 'forum.accept_forbidden', message: 'Решение отмечают автор темы и преподаватель' }, { status: 403 })));
    open();
    await userEvent.setup().click(await screen.findByRole('button', { name: /Отметить решением/ }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Решение отмечают автор темы и преподаватель');
});

it('lets a moderator hide a reply and delete it after confirmation', async () => {
    setSession('teacher');
    let hidden = false; let deleted = false; let hideBody: unknown;
    serve(() => detail({ canModerate: true, canAccept: true }), () => page(deleted ? [] : [reply({ isHidden: hidden })]));
    server.use(
        http.put(`${BASE}/replies/r1/hidden`, async ({ request }) => { hideBody = await request.json(); hidden = true; return new HttpResponse(null, { status: 204 }); }),
        http.delete(`${BASE}/replies/r1`, () => { deleted = true; return new HttpResponse(null, { status: 204 }); }),
    );
    open(); const user = userEvent.setup();
    const replies = await screen.findByRole('list');
    await user.click(within(replies).getByRole('button', { name: 'Скрыть' }));
    expect(await within(replies).findByRole('button', { name: 'Вернуть' })).toBeInTheDocument();
    expect(hideBody).toEqual({ hidden: true });

    await user.click(within(replies).getByRole('button', { name: 'Удалить' }));
    const dialog = screen.getByRole('alertdialog', { name: 'Удалить ответ?' });
    expect(within(dialog).getByRole('button', { name: 'Отмена' })).toHaveFocus();
    await user.keyboard('{Escape}');
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
    expect(deleted).toBe(false);

    await user.click(within(replies).getByRole('button', { name: 'Удалить' }));
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Удалить' }));
    expect(await screen.findByText(/Ответов пока нет/)).toBeInTheDocument();
    expect(deleted).toBe(true);
});

it('moves back to the list after a moderator deletes the topic', async () => {
    setSession('admin');
    serve(() => detail({ canModerate: true }), () => page([]));
    server.use(http.delete(`${BASE}/topics/t1`, () => new HttpResponse(null, { status: 204 })));
    open(); const user = userEvent.setup();
    const topic = await screen.findByRole('article');
    await user.click(within(topic).getByRole('button', { name: 'Удалить' }));
    await user.click(within(screen.getByRole('alertdialog', { name: 'Удалить тему?' })).getByRole('button', { name: 'Удалить' }));
    await waitFor(() => expect(screen.getByLabelText('Current route')).toHaveTextContent('/forum'));
});

it('validates, keeps a draft, blocks double sending and keeps the text on 429', async () => {
    setSession('student');
    let posts = 0; let lastBody: unknown; let limit = true;
    const items = [reply()];
    serve(() => detail(), () => page([...items]));
    server.use(http.post(`${BASE}/topics/t1/replies`, async ({ request }) => {
        posts++; lastBody = await request.json();
        await delay(50);
        if (limit) { limit = false; return HttpResponse.json({ code: 'forum.rate_limited', message: 'Слишком часто. Подождите немного и отправьте снова — текст сохранится' }, { status: 429 }); }
        items.push(reply({ id: 'r2', isMine: true, body: 'Попробуй NEO{abc}', isSpoiler: true }));
        return HttpResponse.json({ id: 'r2' });
    }));
    const first = open(); const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: 'Ответить' }));
    expect(screen.getByRole('alert')).toHaveTextContent('Напишите ответ');
    expect(posts).toBe(0);

    await user.type(screen.getByLabelText('Ваш ответ'), 'Попробуй NEO{{abc}');
    expect(localStorage.getItem('forum:reply-draft:t1')).toBe('Попробуй NEO{abc}');
    first.unmount();

    open();
    expect(await screen.findByLabelText('Ваш ответ')).toHaveValue('Попробуй NEO{abc}');
    expect(screen.getByText('Восстановлен черновик.')).toBeInTheDocument();
    const send = screen.getByRole('button', { name: 'Ответить' });
    await user.dblClick(send);
    expect(await screen.findByRole('alert')).toHaveTextContent('Слишком часто');
    expect(posts).toBe(1);
    expect(screen.getByLabelText('Ваш ответ')).toHaveValue('Попробуй NEO{abc}');

    await user.click(screen.getByRole('button', { name: 'Ответить' }));
    await waitFor(() => expect(screen.getByLabelText('Ваш ответ')).toHaveValue(''));
    expect(await within(screen.getByRole('list')).findByText('Попробуй NEO{abc}')).toBeInTheDocument();
    expect(lastBody).toEqual({ body: 'Попробуй NEO{abc}', isSpoiler: true });
    expect(localStorage.getItem('forum:reply-draft:t1')).toBeNull();
});

it('reveals an unlocked spoiler on demand and loads more replies', async () => {
    setSession('student');
    serve(() => detail({ spoilersUnlocked: true }), p => p === '2'
        ? page([reply({ id: 'r3', body: 'Последний ответ' })], 2, 2)
        : page([reply({ id: 'r2', isSpoiler: true, body: 'Флаг тут' })], 2));
    open(); const user = userEvent.setup();
    const toggle = await screen.findByRole('button', { name: /Показать спойлер/ });
    expect(screen.queryByText('Флаг тут')).not.toBeInTheDocument();
    await user.click(toggle);
    expect(screen.getByText('Флаг тут')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Скрыть спойлер/ })).toHaveAttribute('aria-expanded', 'true');
    await user.click(screen.getByRole('button', { name: 'Показать ещё ответы' }));
    expect(await screen.findByText('Последний ответ')).toBeInTheDocument();
});

it('tells when the topic is gone and retries other failures', async () => {
    setSession('student');
    server.use(http.get(`${BASE}/topics/t1`, () => HttpResponse.json({ code: 'forum.topic_not_found', message: 'Тема не найдена' }, { status: 404 })),
        http.get(`${BASE}/topics/t1/replies`, () => HttpResponse.json(page([]))));
    const gone = open();
    expect(await screen.findByRole('alert')).toHaveTextContent('Тема не найдена: её удалили или скрыли.');
    expect(screen.queryByRole('button', { name: 'Повторить' })).not.toBeInTheDocument();
    gone.unmount();

    let fail = true;
    server.use(http.get(`${BASE}/topics/t1`, () => {
        if (fail) { fail = false; return HttpResponse.error(); }
        return HttpResponse.json(detail());
    }));
    open();
    await userEvent.setup().click(await screen.findByRole('button', { name: 'Повторить' }));
    expect(await screen.findByRole('heading', { name: 'Не работает UNION' })).toBeInTheDocument();
});

it('shows a hidden topic to its author without the reply form', async () => {
    setSession('student');
    serve(() => detail({ isHidden: true, isMine: true, canReply: false }), () => page([]));
    open();
    expect(await screen.findByText(/Тема скрыта модератором/)).toBeInTheDocument();
    expect(screen.queryByLabelText('Ваш ответ')).not.toBeInTheDocument();
});
