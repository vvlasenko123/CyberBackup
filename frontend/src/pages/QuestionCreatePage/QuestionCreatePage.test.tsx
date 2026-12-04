import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { it, expect } from 'vitest';
import { http, HttpResponse } from 'msw';
import QuestionCreatePage from './QuestionCreatePage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
it.each([false, true])('creates question with optional lab=%s after retry', async linked => {
    let body: unknown; let calls = 0;
    server.use(http.get(`${API}/public/api/v1/laboratories`, () => HttpResponse.json({ items: [{ id: 'l1', title: 'Сети' }] })),
        http.post(`${API}/public/api/v1/questions`, async ({ request }) => { body = await request.json(); return ++calls === 1 ? HttpResponse.error() : HttpResponse.json({ id: 'q1' }); }));
    renderPage(<QuestionCreatePage />, '/questions/new', linked ? '/questions/new?lab=сети' : '/questions/new');
    const user = userEvent.setup();
    await screen.findByText(linked ? 'Сети' : '— Не привязывать к лабораторной —');
    await user.type(screen.getByPlaceholderText('Опишите ваш вопрос подробно…'), '   ');
    await user.click(screen.getByRole('button', { name: 'Отправить' }));
    expect(screen.getByText('Введите описание вопроса')).toBeInTheDocument(); expect(calls).toBe(0);
    await user.type(screen.getByPlaceholderText('Опишите ваш вопрос подробно…'), 'Как начать? ');
    await user.click(screen.getByRole('button', { name: 'Отправить' }));
    // Сетевой сбой называется прямо, введённый текст остаётся в форме
    expect(await screen.findByText('Нет связи с сервером. Проверьте интернет и повторите')).toBeInTheDocument();
    expect(screen.getByPlaceholderText('Опишите ваш вопрос подробно…')).toHaveValue('   Как начать? ');
    await user.click(screen.getByRole('button', { name: 'Отправить' }));
    expect(await screen.findByLabelText('Current route')).toHaveTextContent('/questions/q1');
    expect(body).toEqual({ laboratoryId: linked ? 'l1' : null, description: 'Как начать?' });
});

it('shows a server failure with the screen text and trace id', async () => {
    server.use(http.get(`${API}/public/api/v1/laboratories`, () => HttpResponse.json({ items: [] })),
        http.post(`${API}/public/api/v1/questions`, () => HttpResponse.json(
            { code: 'server.internal_error', message: 'Внутренняя ошибка сервера', traceId: 'tc' }, { status: 500 })));
    renderPage(<QuestionCreatePage />, '/questions/new');
    const user = userEvent.setup();
    await screen.findByText('— Не привязывать к лабораторной —');
    await user.type(screen.getByPlaceholderText('Опишите ваш вопрос подробно…'), 'Вопрос');
    await user.click(screen.getByRole('button', { name: 'Отправить' }));
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Не удалось создать вопрос. Попробуйте снова.');
    expect(alert).toHaveTextContent('Код обращения: tc');
});
it('shows a field error from the server next to the description', async () => {
    server.use(http.get(`${API}/public/api/v1/laboratories`, () => HttpResponse.json({ items: [] })),
        http.post(`${API}/public/api/v1/questions`, () => HttpResponse.json({
            code: 'request.invalid', message: 'Проверьте данные запроса', traceId: 't',
            errors: { description: ['Описание слишком длинное'] },
        }, { status: 400 })));
    renderPage(<QuestionCreatePage />, '/questions/new');
    const user = userEvent.setup();
    await screen.findByText('— Не привязывать к лабораторной —');
    await user.type(screen.getByPlaceholderText('Опишите ваш вопрос подробно…'), 'Вопрос');
    await user.click(screen.getByRole('button', { name: 'Отправить' }));
    expect(await screen.findByText('Описание слишком длинное')).toBeInTheDocument();
    expect(screen.getByLabelText('Описание вопроса *')).toHaveAttribute('aria-invalid', 'true');
});
it('reports a failed laboratory list and retries it', async () => {
    let reads = 0;
    server.use(http.get(`${API}/public/api/v1/laboratories`, () => ++reads === 1
        ? new HttpResponse(null, { status: 503 }) : HttpResponse.json({ items: [{ id: 'l1', title: 'Сети' }] })));
    renderPage(<QuestionCreatePage />, '/questions/new');
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Не удалось загрузить список лабораторных');
    await userEvent.setup().click(screen.getByRole('button', { name: 'Повторить' }));
    await screen.findByText('— Не привязывать к лабораторной —');
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(reads).toBe(2);
});

it('preselects the work passed by id from the lab card and sends only its id', async () => {
    let body: unknown;
    server.use(http.get(`${API}/public/api/v1/laboratories`, () => HttpResponse.json({ items: [{ id: 'l1', title: 'Сети' }, { id: 'l2', title: 'Сети' }] })),
        http.post(`${API}/public/api/v1/questions`, async ({ request }) => { body = await request.json(); return HttpResponse.json({ id: 'q2' }); }));
    renderPage(<QuestionCreatePage />, '/questions/new', '/questions/new?labId=l2');
    const user = userEvent.setup();
    await screen.findByText('Сети');
    await user.type(screen.getByPlaceholderText('Опишите ваш вопрос подробно…'), 'Стенд не отвечает');
    await user.click(screen.getByRole('button', { name: 'Отправить' }));
    expect(await screen.findByLabelText('Current route')).toHaveTextContent('/questions/q2');
    // Две работы с одним названием (копия в новом периоде) различаются только идентификатором
    expect(body).toEqual({ laboratoryId: 'l2', description: 'Стенд не отвечает' });
});
