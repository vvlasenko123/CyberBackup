import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { it, expect } from 'vitest';
import { delay, http, HttpResponse } from 'msw';
import DashboardPage from './DashboardPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { setSession } from '../../test/helpers/session';
import { progress, leaderboard } from '../../test/fixtures';
const post = { id: 'p1', title: 'Новости курса', content: 'Начинаем', authorFullName: 'Преподаватель', category: 2, createdAtUtc: '2026-01-01' };

// Главная студента: работы со сроками, вопросы и ведомость для «Дальше»
const studentHub = (labs: object[] = [], questions: object[] = []) => [
    http.get(`${API}/public/api/v1/laboratories`, () => HttpResponse.json({ items: labs, totalCount: labs.length })),
    http.get(`${API}/public/api/v1/questions/my`, () => HttpResponse.json({ items: questions, totalCount: questions.length })),
    http.get(`${API}/public/api/v1/gradebook/my`, () => HttpResponse.json({ laboratories: [] })),
];
// Главная преподавателя: сводка очереди, новые вопросы, работы со сроками
const teacherHub = () => [
    http.get(`${API}/public/api/v1/teacher/reports/summary`, () => HttpResponse.json({ pending: 0, pendingLong: 0, revision: 0, accepted: 0, total: 0, oldestPendingAtUtc: null, longWaitDays: 5 })),
    http.get(`${API}/public/api/v1/teacher/questions`, () => HttpResponse.json({ items: [], totalCount: 0 })),
    http.get(`${API}/public/api/v1/teacher/laboratories`, () => HttpResponse.json({ items: [], totalCount: 0 })),
];
it.each([false, true])('shows news and filters categories despite sidebar failures=%s', async fails => {
    setSession(); let category: string | null = null;
    server.use(...studentHub(), http.get(`${API}/public/api/v1/posts`, ({ request }) => { category = new URL(request.url).searchParams.get('category'); return HttpResponse.json({ items: [post] }); }),
        http.get(`${API}/public/api/v1/laboratories/progress/my`, () => fails ? HttpResponse.error() : HttpResponse.json(progress)),
        http.get(`${API}/public/api/v1/laboratories/progress/leaderboard`, () => fails ? HttpResponse.error() : HttpResponse.json(leaderboard)));
    renderPage(<DashboardPage />); expect(await screen.findByText('Новости курса')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: '+ Объявление' })).not.toBeInTheDocument();
    await userEvent.setup().click(screen.getByRole('button', { name: 'События' }));
    await waitFor(() => expect(category).toBe('0')); await screen.findByText('Новости курса');
});
it('teacher publishes and deletes announcements', async () => {
    setSession('teacher'); let posts: Array<typeof post & { canDelete?: boolean }> = []; let body: unknown;
    server.use(...teacherHub(),
        http.get(`${API}/public/api/v1/posts`, () => HttpResponse.json({ items: posts, totalCount: posts.length })),
        http.post(`${API}/public/api/v1/posts`, async ({ request }) => { body = await request.json(); posts = [{ ...post, canDelete: true }]; return new HttpResponse(null, { status: 201 }); }),
        http.delete(`${API}/public/api/v1/posts/p1`, () => new HttpResponse(null, { status: 204 })));
    renderPage(<DashboardPage />); const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: '+ Объявление' }));
    expect(screen.getByRole('button', { name: 'Опубликовать' })).toBeDisabled();
    await user.type(screen.getByPlaceholderText('Заголовок'), ' Новости курса '); await user.type(screen.getByPlaceholderText('Текст объявления...'), 'Начинаем');
    await user.click(screen.getByRole('button', { name: 'Опубликовать' })); await screen.findByText('Новости курса');
    expect(body).toEqual({ title: 'Новости курса', content: 'Начинаем', category: 2 });
    await user.click(screen.getByTitle('Удалить'));
    const dialog = screen.getByRole('alertdialog', { name: 'Удалить объявление?' });
    expect(within(dialog).getByRole('button', { name: 'Отмена' })).toHaveFocus();
    await user.click(within(dialog).getByRole('button', { name: 'Удалить' }));
    await waitFor(() => expect(screen.queryByText('Новости курса')).not.toBeInTheDocument());
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
});

const studentSidebar = () => [
    ...studentHub(),
    http.get(`${API}/public/api/v1/laboratories/progress/my`, () => HttpResponse.json(progress)),
    http.get(`${API}/public/api/v1/laboratories/progress/leaderboard`, () => HttpResponse.json(leaderboard)),
];

it('keeps the answer of the last chosen category when an older response arrives later', async () => {
    setSession();
    server.use(...studentSidebar(), http.get(`${API}/public/api/v1/posts`, async ({ request }) => {
        const category = new URL(request.url).searchParams.get('category');
        if (category === '0') { await delay(150); return HttpResponse.json({ items: [{ ...post, id: 'e', title: 'Старое событие', category: 0 }], totalCount: 1 }); }
        if (category === '2') return HttpResponse.json({ items: [{ ...post, id: 'i', title: 'Свежая информация' }], totalCount: 1 });
        return HttpResponse.json({ items: [post], totalCount: 1 });
    }));
    renderPage(<DashboardPage />); const user = userEvent.setup();
    await screen.findByText('Новости курса');
    await user.click(screen.getByRole('button', { name: 'События' }));
    await user.click(screen.getByRole('button', { name: 'Информация' }));
    expect(await screen.findByText('Свежая информация')).toBeInTheDocument();
    await new Promise(r => setTimeout(r, 250));
    expect(screen.queryByText('Старое событие')).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Информация' })).toHaveAttribute('aria-pressed', 'true');
});

it('shows delete only on posts the user may delete and explains failures', async () => {
    setSession('teacher');
    const own = { ...post, id: 'own', title: 'Моё объявление', canDelete: true };
    const foreign = { ...post, id: 'foreign', title: 'Чужое объявление', canDelete: false };
    let attempts = 0;
    server.use(...teacherHub(),
        http.get(`${API}/public/api/v1/posts`, () => HttpResponse.json({ items: [own, foreign], totalCount: 2 })),
        http.delete(`${API}/public/api/v1/posts/own`, () => (++attempts === 1 ? HttpResponse.error() : HttpResponse.json({ code: 'post.not_found' }, { status: 404 }))));
    renderPage(<DashboardPage />); const user = userEvent.setup();
    await screen.findByText('Чужое объявление');
    expect(screen.getAllByRole('button', { name: 'Удалить объявление' })).toHaveLength(1);
    await user.click(screen.getByRole('button', { name: 'Удалить объявление' }));
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Удалить' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Нет связи с сервером');
    expect(screen.getByText('Моё объявление')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Удалить объявление' }));
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Удалить' }));
    expect(await screen.findByText(/уже удалено/)).toBeInTheDocument();
    expect(screen.queryByText('Моё объявление')).not.toBeInTheDocument();
});

it('does not delete when the confirmation is cancelled', async () => {
    setSession('admin');
    server.use(http.get(`${API}/public/api/v1/posts`, () => HttpResponse.json({ items: [{ ...post, canDelete: true }], totalCount: 1 })));
    renderPage(<DashboardPage />);
    await screen.findByText('Новости курса');
    const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: 'Удалить объявление' }));
    expect(screen.getByRole('alertdialog')).toHaveTextContent('«Новости курса» исчезнет из ленты у всех');
    await user.keyboard('{Escape}');
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
    expect(screen.getByText('Новости курса')).toBeInTheDocument();
});

it('loads the next page and recovers from a failed feed request', async () => {
    setSession();
    let failFirst = true; const pages: string[] = [];
    server.use(...studentSidebar(), http.get(`${API}/public/api/v1/posts`, ({ request }) => {
        const page = new URL(request.url).searchParams.get('page') ?? '1'; pages.push(page);
        if (failFirst) { failFirst = false; return HttpResponse.json({ code: 'server.internal_error', traceId: 'trace-feed' }, { status: 500 }); }
        return HttpResponse.json(page === '1'
            ? { items: [post], totalCount: 2, page: 1, pageSize: 20 }
            : { items: [{ ...post, id: 'p2', title: 'Вторая страница' }], totalCount: 2, page: 2, pageSize: 20 });
    }));
    renderPage(<DashboardPage />); const user = userEvent.setup();
    expect(await screen.findByRole('alert')).toHaveTextContent('Не удалось загрузить новости');
    expect(screen.getByRole('alert')).toHaveTextContent('Код обращения: trace-feed');
    await user.click(screen.getByRole('button', { name: 'Повторить' }));
    await screen.findByText('Новости курса');
    await user.click(screen.getByRole('button', { name: 'Показать ещё' }));
    expect(await screen.findByText('Вторая страница')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Показать ещё' })).not.toBeInTheDocument();
    expect(pages).toEqual(['1', '1', '2']);
});

it('shows a showcase announcement to the student with a working link and keeps markup as text', async () => {
    setSession();
    const showcase = {
        ...post, id: 'p-show', title: 'Стенд «Защита веб-приложений»',
        content: 'Учебный стенд кафедры.\nОткрыть: https://lab.example.urfu.ru/web-sec. Доступ из сети УрФУ или через VPN.\n<b>не разметка</b> javascript:alert(1)',
    };
    server.use(...studentSidebar(), http.get(`${API}/public/api/v1/posts`, () => HttpResponse.json({ items: [showcase], totalCount: 1 })));
    renderPage(<DashboardPage />);
    const card = (await screen.findByText('Стенд «Защита веб-приложений»')).closest('article')!;
    const link = within(card).getByRole('link', { name: 'https://lab.example.urfu.ru/web-sec' });
    expect(link).toHaveAttribute('href', 'https://lab.example.urfu.ru/web-sec');
    expect(link).toHaveAttribute('target', '_blank');
    expect(link.getAttribute('rel')).toContain('noopener');
    expect(within(card).getAllByRole('link')).toHaveLength(1);
    expect(card.querySelector('b')).toBeNull();
    expect(card).toHaveTextContent('<b>не разметка</b>');
    expect(card).toHaveTextContent('Доступ из сети УрФУ или через VPN.');
});
it('shows an empty feed state', async () => {
    setSession();
    server.use(...studentSidebar(), http.get(`${API}/public/api/v1/posts`, () => HttpResponse.json({ items: [], totalCount: 0 })));
    renderPage(<DashboardPage />);
    expect(await screen.findByText('Новостей нет')).toBeInTheDocument();
});


const DAY = 24 * 60 * 60 * 1000;
const inDays = (days: number) => new Date(Date.now() + days * DAY).toISOString();
const hubLab = (id: string, title: string, extra: object = {}) => ({ id, title, status: 0, maxPoints: 200, deadlineAtUtc: null, flagSubmitted: false, ...extra });

it('puts revisions first, then deadlines, then answers, and links each to its one action', async () => {
    setSession();
    server.use(
        ...studentSidebar().slice(3),
        http.get(`${API}/public/api/v1/posts`, () => HttpResponse.json({ items: [post], totalCount: 1 })),
        http.get(`${API}/public/api/v1/laboratories`, () => HttpResponse.json({ items: [
            hubLab('xss', 'XSS Workshop', { deadlineAtUtc: inDays(2) }),
            hubLab('later', 'Network Sniffing', { deadlineAtUtc: inDays(14) }),
            hubLab('bof', 'Buffer Overflow Basics', { status: 4 }),
            hubLab('done', 'SQL Workshop', { status: 3, deadlineAtUtc: inDays(1) }),
        ], totalCount: 4 })),
        http.get(`${API}/public/api/v1/questions/my`, () => HttpResponse.json({ items: [
            { id: 'q1', laboratoryTitle: 'SQL Workshop', status: 1, createdAtUtc: new Date().toISOString() },
            { id: 'q2', laboratoryTitle: 'XSS Workshop', status: 0, createdAtUtc: new Date().toISOString() },
        ], totalCount: 2 })),
        http.get(`${API}/public/api/v1/gradebook/my`, () => HttpResponse.json({ laboratories: [{ laboratoryId: 'bof', teacherComment: 'Добавьте скриншоты команд' }] })),
    );
    renderPage(<DashboardPage />);
    expect(screen.getAllByRole('status', { name: 'Собираем ваши дела' }).length).toBeGreaterThan(0);
    expect(await screen.findByRole('heading', { name: 'Дальше: 3 дела' })).toBeInTheDocument();
    const cards = within(screen.getByRole('region', { name: 'Дальше: 3 дела' })).getAllByRole('listitem');
    expect(cards).toHaveLength(3);
    expect(cards[0]).toHaveTextContent('Нужны правки');
    expect(cards[0]).toHaveTextContent('«Добавьте скриншоты команд»');
    expect(within(cards[0]).getByRole('link', { name: 'Загрузить исправленную версию' })).toHaveAttribute('href', '/labs/bof/report');
    expect(cards[1]).toHaveTextContent('Срок через 2 дня');
    expect(cards[1]).toHaveTextContent('отчёт не сдан · флаг не сдан · 200 баллов');
    expect(within(cards[2]).getByRole('link', { name: 'Прочитать ответ' })).toHaveAttribute('href', '/questions/q1');
    // Колонка сроков: ближайшие несданные, включая дальше недели; принятая работа не попадает
    const deadlines = screen.getByRole('region', { name: 'Ближайшие сроки' });
    expect(within(deadlines).getAllByRole('link').map(link => link.getAttribute('href'))).toEqual(['/labs/xss', '/labs/later', '/calendar']);
    expect(within(deadlines).getByText('2 дня')).toBeInTheDocument();
});

it('says everything is handed in when nothing waits', async () => {
    setSession();
    server.use(...studentSidebar(), http.get(`${API}/public/api/v1/posts`, () => HttpResponse.json({ items: [], totalCount: 0 })));
    renderPage(<DashboardPage />);
    expect(await screen.findByRole('heading', { name: 'Срочных дел нет' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Открыть лабораторные' })).toHaveAttribute('href', '/labs');
    expect(screen.getByText('Сроков впереди нет')).toBeInTheDocument();
});

it('keeps the plan when questions fail and retries only them', async () => {
    setSession();
    let calls = 0;
    // Первым совпавшим считается обработчик, стоящий раньше: свои ответы — до общих
    server.use(
        http.get(`${API}/public/api/v1/posts`, () => HttpResponse.json({ items: [], totalCount: 0 })),
        http.get(`${API}/public/api/v1/laboratories`, () => HttpResponse.json({ items: [hubLab('xss', 'XSS Workshop', { deadlineAtUtc: inDays(3) })], totalCount: 1 })),
        http.get(`${API}/public/api/v1/questions/my`, () => (++calls === 1 ? HttpResponse.error()
            : HttpResponse.json({ items: [{ id: 'q1', laboratoryTitle: null, status: 1, createdAtUtc: new Date().toISOString() }], totalCount: 1 }))),
        ...studentSidebar(),
    );
    renderPage(<DashboardPage />);
    expect(await screen.findByRole('heading', { name: 'Дальше: 1 дело' })).toBeInTheDocument();
    expect(await screen.findByText('Не удалось проверить ответы на вопросы.')).toBeInTheDocument();
    await userEvent.setup().click(screen.getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByText('Ответ на ваш вопрос')).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Дальше: 2 дела' })).toBeInTheDocument();
});

it('explains a failed work list in the hero and loads it again', async () => {
    setSession();
    let calls = 0;
    server.use(
        http.get(`${API}/public/api/v1/posts`, () => HttpResponse.json({ items: [], totalCount: 0 })),
        http.get(`${API}/public/api/v1/laboratories`, () => (++calls === 1
            ? HttpResponse.json({ code: 'server.internal_error', traceId: 'trace-labs' }, { status: 500 })
            : HttpResponse.json({ items: [], totalCount: 0 }))),
        ...studentSidebar(),
    );
    renderPage(<DashboardPage />);
    const hero = await screen.findByRole('region', { name: 'Дальше' });
    expect(within(hero).getByRole('alert')).toHaveTextContent('trace-labs');
    await userEvent.setup().click(within(hero).getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByRole('heading', { name: 'Срочных дел нет' })).toBeInTheDocument();
});

it('shows the teacher how many works wait, new questions and this week deadlines', async () => {
    setSession('teacher');
    server.use(
        http.get(`${API}/public/api/v1/posts`, () => HttpResponse.json({ items: [], totalCount: 0 })),
        http.get(`${API}/public/api/v1/teacher/reports/summary`, () => HttpResponse.json({
            pending: 6, pendingLong: 2, revision: 3, accepted: 9, total: 18, oldestPendingAtUtc: new Date(Date.now() - 6 * DAY).toISOString(), longWaitDays: 5,
        })),
        http.get(`${API}/public/api/v1/teacher/questions`, ({ request }) => {
            expect(new URL(request.url).searchParams.get('status')).toBe('0');
            return HttpResponse.json({ items: [{ id: 'q1', studentFullName: 'Дарья Лебедева', groupName: 'РИ-102', laboratoryTitle: 'XSS Workshop', description: 'Не открывается подсказка', createdAtUtc: new Date().toISOString() }], totalCount: 2 });
        }),
        http.get(`${API}/public/api/v1/teacher/laboratories`, () => HttpResponse.json({ items: [
            { id: 'l1', title: 'XSS Workshop', deadlineAtUtc: inDays(2), isPublished: true },
            { id: 'l2', title: 'Архивная', deadlineAtUtc: inDays(1), archivedAtUtc: '2026-01-01T00:00:00Z' },
            { id: 'l3', title: 'Далёкая', deadlineAtUtc: inDays(30) },
        ], totalCount: 3 })),
    );
    renderPage(<DashboardPage />);
    expect(await screen.findByRole('heading', { name: '6 работ ждут проверки' })).toBeInTheDocument();
    expect(screen.getByText(/Самая старая сдана 6 дней назад/)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Открыть очередь' })).toHaveAttribute('href', '/teacher/reports');
    expect(screen.getByText('ждут проверки, из них 2 дольше 5 дней')).toBeInTheDocument();
    expect(screen.getByText('50 %')).toBeInTheDocument();
    expect(await screen.findByRole('link', { name: /Дарья Лебедева/ })).toHaveAttribute('href', '/questions/q1');
    const week = screen.getByRole('region', { name: 'Сроки на неделе' });
    expect(within(week).getAllByRole('listitem')).toHaveLength(1);
    expect(within(week).getByText('через 2 дня')).toBeInTheDocument();
});

it('teacher picks the announcement category in the custom list', async () => {
    setSession('teacher'); let body: unknown;
    server.use(...teacherHub(),
        http.get(`${API}/public/api/v1/posts`, () => HttpResponse.json({ items: [], totalCount: 0 })),
        http.post(`${API}/public/api/v1/posts`, async ({ request }) => { body = await request.json(); return new HttpResponse(null, { status: 201 }); }));
    renderPage(<DashboardPage />); const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: '+ Объявление' }));
    const category = screen.getByRole('combobox', { name: 'Категория' });
    expect(category).toHaveTextContent('Информация');
    await user.click(category);
    await user.click(screen.getByRole('option', { name: 'Событие' }));
    expect(category).toHaveTextContent('Событие');
    await user.type(screen.getByPlaceholderText('Заголовок'), 'Зачёт'); await user.type(screen.getByPlaceholderText('Текст объявления...'), 'В пятницу');
    await user.click(screen.getByRole('button', { name: 'Опубликовать' }));
    await waitFor(() => expect(body).toEqual({ title: 'Зачёт', content: 'В пятницу', category: 0 }));
});

it('says how long ago the oldest work was submitted without rounding minutes up to an hour', async () => {
    setSession('teacher');
    // Свой ответ сводки — первым: в одном server.use срабатывает первый подходящий
    server.use(
        http.get(`${API}/public/api/v1/teacher/reports/summary`, () => HttpResponse.json({
            pending: 1, pendingLong: 0, revision: 0, accepted: 0, total: 1, oldestPendingAtUtc: new Date(Date.now() - 6 * 60 * 1000 - 5000).toISOString(), longWaitDays: 5,
        })),
        ...teacherHub(),
        http.get(`${API}/public/api/v1/posts`, () => HttpResponse.json({ items: [], totalCount: 0 })));
    renderPage(<DashboardPage />);
    expect(await screen.findByText(/Самая старая сдана 6 минут назад\./)).toBeInTheDocument();
});

it('makes a link in the teacher comment on the student hub clickable (stand check 09.12)', async () => {
    setSession();
    server.use(
        ...studentSidebar().slice(3),
        http.get(`${API}/public/api/v1/posts`, () => HttpResponse.json({ items: [], totalCount: 0 })),
        http.get(`${API}/public/api/v1/laboratories`, () => HttpResponse.json({ items: [hubLab('bof', 'Buffer Overflow Basics', { status: 4 })], totalCount: 1 })),
        http.get(`${API}/public/api/v1/questions/my`, () => HttpResponse.json({ items: [], totalCount: 0 })),
        http.get(`${API}/public/api/v1/gradebook/my`, () => HttpResponse.json({ laboratories: [{ laboratoryId: 'bof', teacherComment: 'Образец: https://example.org/guide' }] })),
    );
    renderPage(<DashboardPage />);
    const link = await screen.findByRole('link', { name: 'https://example.org/guide' });
    expect(link).toHaveAttribute('target', '_blank');
    expect(link.closest('li')).toHaveTextContent('Нужны правки');
});
