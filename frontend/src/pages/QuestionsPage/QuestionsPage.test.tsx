import { act, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import userEvent from '@testing-library/user-event';
import { it, expect } from 'vitest';
import { http, HttpResponse } from 'msw';
import QuestionsPage from './QuestionsPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { setSession } from '../../test/helpers/session';
const question = { id: 'q1', description: 'Как начать?', laboratoryTitle: 'Сети', status: 0, createdAtUtc: '2026-01-01', studentFullName: 'Иван', groupName: 'РИ-1' };
it('opens a student question', async () => {
    setSession(); server.use(http.get(`${API}/public/api/v1/questions/my`, () => HttpResponse.json([question])));
    renderPage(<QuestionsPage />); await userEvent.setup().click(await screen.findByText('Как начать?'));
    expect(screen.getByLabelText('Current route')).toHaveTextContent('/questions/q1');
});
it.each([false, true])('shows student empty/error state: error=%s', async error => {
    setSession(); server.use(http.get(`${API}/public/api/v1/questions/my`, () => error ? HttpResponse.error() : HttpResponse.json([])));
    renderPage(<QuestionsPage />);
    // Сетевой сбой называется прямо: «нет связи», а не общее «не удалось»
    expect(await screen.findByText(error ? 'Нет связи с сервером. Проверьте интернет и повторите' : 'У вас пока нет вопросов')).toBeInTheDocument();
});
it('retries the student list after a server failure', async () => {
    setSession(); let reads = 0;
    server.use(http.get(`${API}/public/api/v1/questions/my`, () => ++reads === 1
        ? HttpResponse.json({ code: 'server.internal_error', message: 'Внутренняя ошибка сервера', traceId: 'tq' }, { status: 500 })
        : HttpResponse.json([question])));
    renderPage(<QuestionsPage />);
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Не удалось загрузить вопросы');
    expect(alert).toHaveTextContent('Код обращения: tq');
    await userEvent.setup().click(screen.getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByText('Как начать?')).toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
});
it('keeps the teacher list consistent when an earlier filter request fails late', async () => {
    setSession('teacher'); let calls = 0;
    server.use(http.get(`${API}/public/api/v1/teacher/questions/lab-titles`, () => HttpResponse.json([])),
        http.get(`${API}/public/api/v1/teacher/questions`, async ({ request }) => {
            calls++;
            if (!new URL(request.url).searchParams.get('status')) return HttpResponse.json({ code: 'server.internal_error', message: 'x' }, { status: 500 });
            return HttpResponse.json({ items: [question], totalCount: 1 });
        }));
    renderPage(<QuestionsPage />); const user = userEvent.setup();
    expect(await screen.findByRole('alert')).toHaveTextContent('Не удалось загрузить вопросы');
    await user.click(screen.getByRole('combobox', { name: 'Статус' }));
    await user.click(screen.getByRole('option', { name: 'Открытые' }));
    expect(await screen.findByText('Как начать?')).toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(calls).toBe(2);
});
it('sends teacher status, laboratory and search filters to the API', async () => {
    setSession('teacher'); let params = new URLSearchParams();
    server.use(http.get(`${API}/public/api/v1/teacher/questions/lab-titles`, () => HttpResponse.json(['Сети'])),
        http.get(`${API}/public/api/v1/teacher/questions`, ({ request }) => { params = new URL(request.url).searchParams; return HttpResponse.json({ items: [question], totalCount: 1 }); }));
    renderPage(<QuestionsPage />); const user = userEvent.setup(); await screen.findByText('Как начать?');
    expect(document.querySelector('select')).toBeNull();
    await user.click(screen.getByRole('combobox', { name: 'Статус' }));
    await user.click(screen.getByRole('option', { name: 'Закрытые' }));
    await user.click(screen.getByRole('combobox', { name: 'Лабораторная' }));
    await user.click(screen.getByRole('option', { name: 'Сети' }));
    await user.type(screen.getByRole('textbox'), 'Иван');
    await waitFor(() => expect(Object.fromEntries(params)).toMatchObject({ status: '2', laboratoryTitle: 'Сети', search: 'Иван' }));
    await screen.findByText('Как начать?');
});

function pending() {
    let release!: () => void;
    const promise = new Promise<void>(resolve => { release = resolve; });
    return { promise, release };
}

it('shows question card skeletons in the real card markup until the list arrives', async () => {
    setSession(); const gate = pending();
    server.use(http.get(`${API}/public/api/v1/questions/my`, async () => { await gate.promise; return HttpResponse.json([question]); }));
    const { container } = renderPage(<QuestionsPage />);
    const region = screen.getByRole('status', { name: 'Загрузка вопросов' });
    expect(region).toHaveAttribute('aria-busy', 'true');
    expect(region.querySelectorAll('.qst-card .qst-card__header')).toHaveLength(5);
    await act(async () => gate.release());
    expect(await screen.findByText('Как начать?')).toBeInTheDocument();
    expect(container.querySelector('[aria-busy="true"]')).not.toBeInTheDocument();
});

it('keeps the teacher filters in place while lab titles and questions load', async () => {
    setSession('teacher'); const gate = pending();
    server.use(
        http.get(`${API}/public/api/v1/teacher/questions/lab-titles`, async () => { await gate.promise; return HttpResponse.json(['Сети']); }),
        http.get(`${API}/public/api/v1/teacher/questions`, async () => { await gate.promise; return HttpResponse.json({ items: [question], totalCount: 1 }); }),
    );
    const { container } = renderPage(<QuestionsPage />);
    // Пока названия работ грузятся — неактивная заглушка того же поля, а не другой элемент
    expect(container.querySelector('.qst-filters .qst-filter-select.qst-control--skeleton')).toHaveTextContent('Все лабораторные');
    expect(screen.getByRole('status', { name: 'Загрузка вопросов' }).querySelectorAll('.qst-card__desc')).toHaveLength(5);
    await act(async () => gate.release());
    expect(await screen.findByText('Иван')).toBeInTheDocument();
    expect(screen.getAllByRole('combobox')).toHaveLength(2);
    expect(container.querySelector('.qst-control--skeleton')).not.toBeInTheDocument();
});

it('opens a question card as a real link, so it works from the keyboard', async () => {
    setSession();
    server.use(http.get(`${API}/public/api/v1/questions/my`, () => HttpResponse.json([{ ...question, id: 'q9', description: 'Не открывается стенд' }])));
    renderPage(<QuestionsPage />);
    const card = await screen.findByRole('link', { name: /Не открывается стенд/ });
    expect(card).toHaveAttribute('href', '/questions/q9');
});

function Where() {
    const location = useLocation();
    return <output aria-label="Route with search">{location.pathname}{location.search}</output>;
}
function openQuestions(entry: string, state?: object) {
    render(<MemoryRouter initialEntries={[{ pathname: '/questions', search: entry, state }]}><Routes>
        <Route path="/questions" element={<><QuestionsPage /><Where /></>} />
        <Route path="*" element={<Where />} />
    </Routes></MemoryRouter>);
}

it('shows the student only the questions of the work opened from its card and lets them see all again', async () => {
    setSession();
    server.use(http.get(`${API}/public/api/v1/questions/my`, () => HttpResponse.json([
        { ...question, id: 'a', laboratoryId: 'lab-7', laboratoryTitle: 'Сети', description: 'Про сети' },
        { ...question, id: 'b', laboratoryId: 'lab-8', laboratoryTitle: 'Linux', description: 'Про Linux' },
    ])));
    openQuestions('?labId=lab-7');
    expect(await screen.findByText('Про сети')).toBeInTheDocument();
    expect(screen.queryByText('Про Linux')).not.toBeInTheDocument();
    expect(screen.getByText('Вопросы по работе «Сети»')).toBeInTheDocument();
    const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: 'Показать все' }));
    expect(await screen.findByText('Про Linux')).toBeInTheDocument();
    expect(screen.getByLabelText('Route with search')).toHaveTextContent(/^\/questions$/);
});

it('asks a new question about the same work from the filtered list, and explains an empty one', async () => {
    setSession();
    server.use(http.get(`${API}/public/api/v1/questions/my`, () => HttpResponse.json([])));
    openQuestions('?labId=lab-7', { labTitle: 'Сети' });
    expect(await screen.findByText('По этой работе вопросов пока нет. Задайте первый.')).toBeInTheDocument();
    expect(screen.getByText('Вопросы по работе «Сети»')).toBeInTheDocument();
    await userEvent.setup().click(screen.getByRole('button', { name: /Задать вопрос/ }));
    expect(screen.getByLabelText('Route with search')).toHaveTextContent('/questions/new?labId=lab-7');
});

it('asks the server for the teacher questions of one work by its id', async () => {
    setSession('teacher');
    let params = new URLSearchParams();
    server.use(http.get(`${API}/public/api/v1/teacher/questions/lab-titles`, () => HttpResponse.json(['Сети'])),
        http.get(`${API}/public/api/v1/teacher/questions`, ({ request }) => {
            params = new URL(request.url).searchParams;
            return HttpResponse.json({ items: [{ ...question, laboratoryId: 'lab-7' }], totalCount: 1 });
        }));
    openQuestions('?labId=lab-7', { labTitle: 'Сети' });
    expect(await screen.findByText('Иван')).toBeInTheDocument();
    expect(params.get('laboratoryId')).toBe('lab-7');
    expect(params.get('laboratoryTitle')).toBeNull();
    expect(screen.getByText('Вопросы по работе «Сети»')).toBeInTheDocument();
    expect(screen.queryByRole('combobox', { name: 'Лабораторная' })).not.toBeInTheDocument();
});
