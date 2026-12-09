import { screen, within, waitFor } from '@testing-library/react';
import userEvent, { type UserEvent } from '@testing-library/user-event';
import { beforeEach, it, expect, vi } from 'vitest';
import { http, HttpResponse } from 'msw';
import LabCreatePage from './LabCreatePage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';

// Сценарии проходят форму целиком (много ввода): под параллельной нагрузкой 5 с по умолчанию не хватает
vi.setConfig({ testTimeout: 20_000 });

const labsApi = `${API}/public/api/v1/teacher/laboratories`;

beforeEach(() => {
    server.use(http.get(`${labsApi}/blocks`, () => HttpResponse.json(['Веб-безопасность'])),
        http.get(`${API}/public/api/v1/teacher/groups`, () => HttpResponse.json([
            { id: 'group-a', name: 'Группа А' }, { id: 'group-b', name: 'Группа Б' },
        ])));
});

const next = (user: UserEvent) => user.click(screen.getByRole('button', { name: /^Дальше/ }));

async function fillBasics(user: UserEvent) {
    await user.type(screen.getByLabelText(/^Название/), '  CSRF и подделка запросов  ');
    await user.type(screen.getByLabelText(/^Блок/), 'Веб-безопасность');
    await user.type(screen.getByLabelText(/^Баллы/), '120');
}

it('walks the steps, checks each one, previews the student card and creates the work with hints (m12)', async () => {
    let body: Record<string, unknown> | undefined;
    server.use(http.post(labsApi, async ({ request }) => { body = await request.json() as Record<string, unknown>; return HttpResponse.json({ id: 'new' }); }));
    renderPage(<LabCreatePage />, '/labs/create', '/labs/create?group=group-b');
    const user = userEvent.setup({ delay: null });

    // Шаг 1: пустые обязательные поля не пускают дальше и подсвечиваются
    await next(user);
    expect(screen.getByText('Проверьте отмеченные поля')).toBeInTheDocument();
    expect(screen.getByLabelText(/^Название/)).toHaveAttribute('aria-invalid', 'true');
    expect(screen.getByText('Введите название работы')).toBeInTheDocument();
    expect(screen.getByText('Укажите блок, например «Веб-безопасность»')).toBeInTheDocument();
    await fillBasics(user);
    expect(screen.getByRole('complementary', { name: 'Глазами студента' })).toHaveTextContent('CSRF и подделка запросов');
    await next(user);

    // Шаг 2: задание обязательно, у подсказки — текст и штраф не больше максимума
    expect(screen.getByRole('heading', { name: 'Содержание и подсказки' })).toHaveFocus();
    await user.click(screen.getByRole('button', { name: 'Добавить подсказку' }));
    await user.clear(screen.getByLabelText('Штраф, баллов'));
    await user.type(screen.getByLabelText('Штраф, баллов'), '500');
    await next(user);
    expect(screen.getByText('Опишите задание: что студент должен сделать')).toBeInTheDocument();
    expect(screen.getByText('Текст подсказки не может быть пустым')).toBeInTheDocument();
    expect(screen.getByText('Штраф — целое число от 0 до максимума баллов')).toBeInTheDocument();
    await user.type(screen.getByLabelText(/^Задание/), 'Найдите форму без токена');
    await user.type(screen.getByLabelText(/^Текст/), 'Посмотрите на заголовок Origin');
    await user.clear(screen.getByLabelText('Штраф, баллов'));
    await user.type(screen.getByLabelText('Штраф, баллов'), '15');
    await next(user);

    // Шаг 3: флаг; шаг 4: группа из карточки группы уже выбрана
    expect(screen.getByRole('heading', { name: 'Флаг' })).toBeInTheDocument();
    await next(user);
    expect(screen.getByRole('heading', { name: 'Кому назначить и до какого срока' })).toBeInTheDocument();
    expect(screen.getByRole('checkbox', { name: 'Опубликовать сразу после сохранения' })).toBeChecked();
    await next(user);

    // Шаг 5: та же карточка, что у студента, без возможности нажать
    const preview = screen.getByRole('region', { name: 'Глазами студента' });
    expect(within(preview).getByRole('heading', { name: 'CSRF и подделка запросов' })).toBeInTheDocument();
    expect(within(preview).getByText('Подсказка 1')).toBeInTheDocument();
    expect(preview.querySelector('[inert]')).toBeInTheDocument();
    expect(screen.getByText('1 подсказка, платных 1')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Создать работу' }));
    expect(await screen.findByLabelText('Current route')).toHaveTextContent('/labs/new');
    expect(body).toMatchObject({
        title: 'CSRF и подделка запросов', block: 'Веб-безопасность', maxPoints: 120, description: 'Найдите форму без токена',
        isPublished: true, groupIds: ['group-b'], environmentUrl: null, deadlineAtUtc: null,
        hints: [{ id: null, orderNumber: 1, title: null, text: 'Посмотрите на заголовок Origin', penaltyPoints: 15 }],
    });
    // После создания черновик больше не предлагается
    expect(localStorage.getItem('lab-wizard-draft:v1:new')).toBeNull();
});

it('saves a draft by itself, offers it back and never stores the flag', async () => {
    const first = renderPage(<LabCreatePage />, '/labs/create', '/labs/create');
    const user = userEvent.setup({ delay: null });
    await fillBasics(user);
    await next(user);
    await user.type(screen.getByLabelText(/^Задание/), 'Черновое задание');
    await next(user);
    await user.click(screen.getByRole('checkbox', { name: 'Студенты сдают флаг' }));
    await user.type(screen.getByRole('textbox', { name: 'Флаг' }), 'NEO{secret}');
    expect(await screen.findByText(/Черновик сохранён автоматически/, {}, { timeout: 3000 })).toBeInTheDocument();
    await waitFor(() => expect(localStorage.getItem('lab-wizard-draft:v1:new')).toContain('Черновое задание'));
    expect(localStorage.getItem('lab-wizard-draft:v1:new')).not.toContain('NEO{secret}');
    first.unmount();

    renderPage(<LabCreatePage />, '/labs/create', '/labs/create');
    expect(screen.getByText(/Есть несохранённый черновик/)).toHaveTextContent('Флаг в черновике не хранится');
    await user.click(screen.getByRole('button', { name: 'Продолжить черновик' }));
    expect(screen.getByRole('heading', { name: 'Флаг' })).toBeInTheDocument();
    expect(screen.getByRole('textbox', { name: 'Флаг' })).toHaveValue('');
    await user.click(screen.getByRole('button', { name: 'Назад' }));
    expect(screen.getByLabelText(/^Задание/)).toHaveValue('Черновое задание');
});

it('keeps everything after a failed save and saves on retry', async () => {
    let calls = 0;
    server.use(http.post(labsApi, () => ++calls === 1
        ? HttpResponse.json({ code: 'laboratory.title_required', message: 'Название обязательно', traceId: 't1' }, { status: 400 })
        : HttpResponse.json({ id: 'new' })));
    renderPage(<LabCreatePage />, '/labs/create', '/labs/create');
    const user = userEvent.setup({ delay: null });
    await fillBasics(user);
    await next(user);
    await user.type(screen.getByLabelText(/^Задание/), 'Задание');
    await next(user); await next(user);
    await user.click(screen.getByRole('checkbox', { name: 'Опубликовать сразу после сохранения' }));
    await next(user);
    await user.click(screen.getByRole('button', { name: 'Создать работу' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Код обращения: t1');
    expect(screen.getByText('останется черновиком')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Создать работу' }));
    expect(await screen.findByLabelText('Current route')).toHaveTextContent('/labs/new');
    expect(calls).toBe(2);
});

it('retries loading the groups on the groups step and limits the work to the chosen group', async () => {
    let attempts = 0; let body: Record<string, unknown> | undefined;
    server.use(http.get(`${API}/public/api/v1/teacher/groups`, () => ++attempts === 1
        ? HttpResponse.error() : HttpResponse.json([{ id: 'group-a', name: 'Группа А' }])),
        http.post(labsApi, async ({ request }) => { body = await request.json() as Record<string, unknown>; return HttpResponse.json({ id: 'new' }); }));
    renderPage(<LabCreatePage />, '/labs/create', '/labs/create');
    const user = userEvent.setup({ delay: null });
    await fillBasics(user);
    await next(user);
    await user.type(screen.getByLabelText(/^Задание/), 'Задание');
    await next(user); await next(user);
    // Сбой загрузки виден под полем, без открытия списка
    await user.click(await screen.findByRole('button', { name: 'Повторить' }));
    await user.click(screen.getByRole('button', { name: 'Группы Все группы' }));
    await user.click(await screen.findByRole('option', { name: 'Группа А' }));
    expect(screen.getByRole('option', { name: 'Все группы' })).toHaveAttribute('aria-selected', 'false');
    await user.click(screen.getByRole('button', { name: 'Готово' }));
    expect(screen.getByRole('button', { name: 'Группы Группа А' })).toHaveAttribute('aria-expanded', 'false');
    await next(user);
    expect(screen.getByText('1 группа')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Создать работу' }));
    expect(await screen.findByLabelText('Current route')).toHaveTextContent('/labs/new');
    expect(body).toMatchObject({ groupIds: ['group-a'] });
    expect(attempts).toBe(2);
});

it('limits the short description, picks the difficulty in the custom list and sets the deadline in the calendar field', async () => {
    let body: Record<string, unknown> | undefined;
    server.use(http.post(labsApi, async ({ request }) => { body = await request.json() as Record<string, unknown>; return HttpResponse.json({ id: 'new' }); }));
    renderPage(<LabCreatePage />, '/labs/create', '/labs/create');
    const user = userEvent.setup({ delay: null });
    const short = screen.getByLabelText('Краткое описание');
    expect(short).toHaveAttribute('maxLength', '300');
    expect(screen.getByText('0/300')).toBeInTheDocument();
    await user.type(short, 'Одна строка');
    expect(screen.getByText('11/300')).toBeInTheDocument();
    const difficulty = screen.getByRole('combobox', { name: 'Сложность Лёгкая' });
    await user.click(difficulty);
    await user.click(screen.getByRole('option', { name: 'Сложная' }));
    expect(difficulty).toHaveAccessibleName('Сложность Сложная');
    await fillBasics(user);
    await next(user);
    await user.type(screen.getByLabelText(/^Задание/), 'Задание');
    await next(user);
    // На шаге флага один заголовок «Флаг», подпись раздела — только для чтения с экрана
    expect(screen.getByRole('heading', { name: 'Флаг' })).toBeInTheDocument();
    expect(screen.getByText('Проверка флагом')).toHaveClass('lwz-sr-only');
    await next(user);
    const deadline = screen.getByRole('textbox', { name: 'Срок сдачи' });
    expect(deadline).toHaveAttribute('placeholder', 'ДД.ММ.ГГГГ, ЧЧ:ММ');
    await user.type(deadline, '201220301830');
    expect(deadline).toHaveValue('20.12.2030, 18:30');
    expect(screen.getByRole('button', { name: 'Очистить' })).toBeInTheDocument();
    await next(user);
    await user.click(screen.getByRole('button', { name: 'Создать работу' }));
    expect(await screen.findByLabelText('Current route')).toHaveTextContent('/labs/new');
    expect(body).toMatchObject({ shortDescription: 'Одна строка', difficulty: 3, deadlineAtUtc: new Date(2030, 11, 20, 18, 30).toISOString() });
});

async function createWithManual(user: UserEvent, fileName: string) {
    await fillBasics(user);
    await next(user);
    await user.type(screen.getByLabelText(/^Задание/), 'Короткое условие, подробности в методичке');
    await user.upload(screen.getByLabelText('Методичка'), new File(['%PDF-1.7'], fileName, { type: 'application/pdf' }));
    await next(user); await next(user); await next(user);
    expect(screen.getByText(`методичка «${fileName}»`)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Создать работу' }));
}

it('creates the work, then uploads the chosen manual to it', async () => {
    const calls: string[] = [];
    server.use(http.post(labsApi, () => { calls.push('create'); return HttpResponse.json({ id: 'new' }); }),
        http.put(`${labsApi}/new/manual`, async ({ request }) => {
            calls.push(`manual ${((await request.formData()).get('file') as File).name}`);
            return HttpResponse.json({ id: 'm1', fileName: 'ЛР-5.pdf', contentType: 'application/pdf', sizeBytes: 8 });
        }));
    renderPage(<LabCreatePage />, '/labs/create', '/labs/create');
    const user = userEvent.setup({ delay: null });
    await createWithManual(user, 'ЛР-5.pdf');
    expect(await screen.findByLabelText('Current route')).toHaveTextContent('/labs/new');
    expect(calls).toEqual(['create', 'manual ЛР-5.pdf']);
});

it('sends the teacher to editing when the work is created but the manual upload fails, instead of creating a duplicate', async () => {
    let creates = 0;
    server.use(http.post(labsApi, () => { creates++; return HttpResponse.json({ id: 'new' }); }),
        http.put(`${labsApi}/new/manual`, () => HttpResponse.json({ code: 'laboratory_manual.invalid_file_type', message: 'x' }, { status: 400 })));
    renderPage(<LabCreatePage />, '/labs/create', '/labs/create');
    const user = userEvent.setup({ delay: null });
    await createWithManual(user, 'broken.pdf');
    expect(await screen.findByLabelText('Current route')).toHaveTextContent('/labs/new/edit');
    expect(creates).toBe(1);
});
