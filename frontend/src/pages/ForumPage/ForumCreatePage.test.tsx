import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { it, expect } from 'vitest';
import { delay, http, HttpResponse } from 'msw';
import ForumCreatePage from './ForumCreatePage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { setSession } from '../../test/helpers/session';

const BASE = `${API}/public/api/v1/forum`;
const labs = () => http.get(`${BASE}/laboratories`, () => HttpResponse.json([{ id: 'l1', title: 'SQL-инъекции' }]));
const open = () => renderPage(<ForumCreatePage />, '/forum/new', '/forum/new');

it('validates fields on the client, including flags in a public topic', async () => {
    setSession('student');
    let posted = false;
    server.use(labs(), http.post(`${BASE}/topics`, () => { posted = true; return HttpResponse.json({ id: 'x' }); }));
    open(); const user = userEvent.setup();
    await screen.findByRole('combobox', { name: /^Лабораторная \(необязательно\)/ });
    await user.type(screen.getByLabelText('Заголовок'), 'ab');
    await user.click(screen.getByRole('button', { name: 'Опубликовать' }));
    expect(screen.getByLabelText('Заголовок')).toHaveAttribute('aria-invalid', 'true');
    expect(screen.getByText('Заголовок — от 3 до 200 символов.')).toBeInTheDocument();
    expect(screen.getByText('Опишите вопрос.')).toBeInTheDocument();

    await user.type(screen.getByLabelText('Заголовок'), 'с флагом');
    await user.type(screen.getByLabelText('Описание'), 'Мой флаг NEO{{secret}');
    await user.click(screen.getByRole('button', { name: 'Опубликовать' }));
    expect(screen.getByText(/Уберите флаг/)).toBeInTheDocument();
    expect(posted).toBe(false);
});

it('publishes once, links the laboratory, clears the draft and opens the topic', async () => {
    setSession('teacher');
    let posts = 0; let body: unknown;
    server.use(labs(), http.post(`${BASE}/topics`, async ({ request }) => {
        posts++; body = await request.json(); await delay(50);
        return HttpResponse.json({ id: 'new-topic' });
    }));
    open(); const user = userEvent.setup();
    await user.click(await screen.findByRole('combobox', { name: /^Лабораторная \(необязательно\)/ }));
    await user.click(await screen.findByRole('option', { name: 'SQL-инъекции' }));
    await user.type(screen.getByLabelText('Заголовок'), '  Разбор SQLi  ');
    await user.type(screen.getByLabelText('Описание'), 'Как найти колонку?');
    expect(JSON.parse(localStorage.getItem('forum:topic-draft') ?? '{}')).toMatchObject({ laboratoryId: 'l1', body: 'Как найти колонку?' });
    await user.dblClick(screen.getByRole('button', { name: 'Опубликовать' }));
    await waitFor(() => expect(screen.getByLabelText('Current route')).toHaveTextContent('/forum/new-topic'));
    expect(posts).toBe(1);
    expect(body).toEqual({ title: 'Разбор SQLi', body: 'Как найти колонку?', laboratoryId: 'l1' });
    expect(localStorage.getItem('forum:topic-draft')).toBeNull();
});

it('keeps the text after a server failure and restores it as a draft', async () => {
    setSession('student');
    server.use(labs(), http.post(`${BASE}/topics`, () =>
        HttpResponse.json({ code: 'forum.laboratory_invalid', message: 'Выберите лабораторную из списка доступных вам' }, { status: 400 })));
    const first = open(); const user = userEvent.setup();
    await user.click(await screen.findByRole('combobox', { name: /^Лабораторная \(необязательно\)/ }));
    await user.click(await screen.findByRole('option', { name: 'SQL-инъекции' }));
    await user.type(screen.getByLabelText('Заголовок'), 'Вопрос по стенду');
    await user.type(screen.getByLabelText('Описание'), 'Стенд не отвечает');
    await user.click(screen.getByRole('button', { name: 'Опубликовать' }));
    expect(await screen.findByText('Выберите лабораторную из списка доступных вам')).toBeInTheDocument();
    const labField = screen.getByRole('combobox', { name: /^Лабораторная \(необязательно\)/ });
    expect(labField).toHaveAttribute('aria-invalid', 'true');
    expect(labField).toHaveAccessibleDescription('Выберите лабораторную из списка доступных вам');
    first.unmount();

    server.use(http.post(`${BASE}/topics`, () => HttpResponse.error()));
    open();
    expect(await screen.findByText('Восстановлен черновик.')).toBeInTheDocument();
    expect(screen.getByLabelText('Заголовок')).toHaveValue('Вопрос по стенду');
    expect(screen.getByLabelText('Описание')).toHaveValue('Стенд не отвечает');
    await user.click(screen.getByRole('button', { name: 'Опубликовать' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Нет связи с сервером');
    expect(screen.getByLabelText('Описание')).toHaveValue('Стенд не отвечает');
});

it('still allows a topic without a laboratory when the list fails', async () => {
    setSession('admin');
    server.use(http.get(`${BASE}/laboratories`, () => HttpResponse.error()));
    open();
    expect(await screen.findByText(/фильтр по работе пока недоступен/)).toBeInTheDocument();
    expect(screen.getByRole('combobox', { name: /^Лабораторная \(необязательно\)/ })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Опубликовать' })).toBeEnabled();
});
