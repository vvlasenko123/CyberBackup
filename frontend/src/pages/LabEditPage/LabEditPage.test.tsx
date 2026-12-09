import { act, screen, within } from '@testing-library/react';
import userEvent, { type UserEvent } from '@testing-library/user-event';
import { beforeEach, describe, it, expect, vi } from 'vitest';
import { http, HttpResponse } from 'msw';
import LabEditPage from './LabEditPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { labDetail } from '../../test/fixtures';

// Сценарии проходят форму целиком (много ввода): под параллельной нагрузкой 5 с по умолчанию не хватает
vi.setConfig({ testTimeout: 20_000 });

const labApi = `${API}/public/api/v1/teacher/laboratories/lab-1`;
const withHints = {
    ...labDetail,
    hints: [
        { id: 'h2', orderNumber: 2, title: null, text: 'Вторая', penaltyPoints: 3 },
        { id: 'h1', orderNumber: 1, title: 'Разведка', text: 'Первая', penaltyPoints: 0 },
    ],
};

beforeEach(() => {
    server.use(http.get(`${API}/public/api/v1/teacher/groups`, () => HttpResponse.json([
        { id: 'group-a', name: 'Группа А' }, { id: 'group-b', name: 'Группа Б' },
    ])));
});

async function toPreview(user: UserEvent) {
    for (let i = 0; i < 4; i++) await user.click(screen.getByRole('button', { name: /^Дальше/ }));
}

it('edits through the same steps and keeps the saved hints with their ids instead of deleting them', async () => {
    let body: Record<string, unknown> | undefined;
    server.use(http.get(labApi, () => HttpResponse.json(withHints)),
        http.get(`${API}/public/api/v1/teacher/laboratories/blocks`, () => HttpResponse.error()),
        http.put(labApi, async ({ request }) => { body = await request.json() as Record<string, unknown>; return new HttpResponse(null, { status: 204 }); }));
    renderPage(<LabEditPage />, '/labs/:labId/edit', '/labs/lab-1/edit');
    const user = userEvent.setup({ delay: null });
    const title = await screen.findByDisplayValue(labDetail.title);
    await user.clear(title); await user.type(title, ' Обновлено ');
    await user.click(screen.getByRole('button', { name: /^Дальше/ }));
    // Подсказки пришли в порядке номеров; вторую поднимаем наверх
    expect(screen.getAllByLabelText(/^Текст/).map(input => (input as HTMLTextAreaElement).value)).toEqual(['Первая', 'Вторая']);
    await user.click(screen.getByRole('button', { name: 'Поднять подсказку 2' }));
    for (let i = 0; i < 3; i++) await user.click(screen.getByRole('button', { name: /^Дальше/ }));
    await user.click(screen.getByRole('button', { name: 'Сохранить изменения' }));
    expect(await screen.findByLabelText('Current route')).toHaveTextContent('/labs/lab-1');
    expect(body).toMatchObject({
        title: 'Обновлено', isPublished: false, maxPoints: 10, sortOrder: 2,
        hints: [
            { id: 'h2', orderNumber: 1, text: 'Вторая', penaltyPoints: 3 },
            { id: 'h1', orderNumber: 2, title: 'Разведка', text: 'Первая', penaltyPoints: 0 },
        ],
    });
});

it('preserves values on save failure and saves on retry with an unchanged deadline', async () => {
    let attempts = 0; let body: Record<string, unknown> | undefined;
    server.use(http.get(labApi, () => HttpResponse.json({ ...labDetail, isPublished: true, deadlineAtUtc: '2027-03-10T12:30:00.000Z' })),
        http.get(`${API}/public/api/v1/teacher/laboratories/blocks`, () => HttpResponse.json(['Сети'])),
        http.put(labApi, async ({ request }) => {
            body = await request.json() as Record<string, unknown>;
            return ++attempts === 1 ? HttpResponse.json({ message: 'Ошибка сохранения' }, { status: 500 }) : new HttpResponse(null, { status: 204 });
        }));
    renderPage(<LabEditPage />, '/labs/:labId/edit', '/labs/lab-1/edit');
    const user = userEvent.setup({ delay: null });
    await screen.findByDisplayValue(labDetail.title);
    await toPreview(user);
    await user.click(screen.getByRole('button', { name: 'Сохранить изменения' }));
    expect(await screen.findByText(/Ошибка сохранения|Не удалось сохранить изменения/)).toBeInTheDocument();
    expect(screen.getByText('будет опубликована')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Сохранить изменения' }));
    expect(await screen.findByLabelText('Current route')).toHaveTextContent('/labs/lab-1');
    expect(body).toMatchObject({ isPublished: true, deadlineAtUtc: '2027-03-10T12:30:00.000Z' });
});

it.each([false, true])('preserves selected groups or explicitly restores all groups (all=%s)', async all => {
    let body: Record<string, unknown> | undefined;
    server.use(http.get(labApi, () => HttpResponse.json({ ...labDetail, restrictToGroups: true, groupIds: ['group-a'] })),
        http.get(`${API}/public/api/v1/teacher/laboratories/blocks`, () => HttpResponse.json([])),
        http.put(labApi, async ({ request }) => { body = await request.json() as Record<string, unknown>; return new HttpResponse(null, { status: 204 }); }));
    renderPage(<LabEditPage />, '/labs/:labId/edit', '/labs/lab-1/edit');
    const user = userEvent.setup({ delay: null });
    await screen.findByDisplayValue(labDetail.title);
    for (let i = 0; i < 3; i++) await user.click(screen.getByRole('button', { name: /^Дальше/ }));
    await user.click(await screen.findByRole('button', { name: 'Группы Группа А' }));
    expect(screen.getByRole('option', { name: 'Группа А' })).toHaveAttribute('aria-selected', 'true');
    if (all) await user.click(screen.getByRole('option', { name: 'Все группы' }));
    await user.click(screen.getByRole('button', { name: /^Дальше/ }));
    await user.click(screen.getByRole('button', { name: 'Сохранить изменения' }));
    expect(await screen.findByLabelText('Current route')).toHaveTextContent('/labs/lab-1');
    expect(body).toMatchObject({ groupIds: all ? [] : ['group-a'] });
});

it('shows the wizard skeleton while loading and retries a failed load', async () => {
    let calls = 0;
    let release!: () => void; const gate = new Promise<void>(resolve => { release = resolve; });
    server.use(
        http.get(labApi, async () => {
            calls += 1;
            if (calls === 1) { await gate; return HttpResponse.json({ code: 'server.internal_error', traceId: 'trace-lab' }, { status: 500 }); }
            return HttpResponse.json(labDetail);
        }),
        http.get(`${API}/public/api/v1/teacher/laboratories/blocks`, () => HttpResponse.json([])),
    );
    const { container } = renderPage(<LabEditPage />, '/labs/:labId/edit', '/labs/lab-1/edit');
    const region = screen.getByRole('status', { name: 'Загрузка формы работы' });
    expect(region).toHaveAttribute('aria-busy', 'true');
    // Те же пять шагов, что у мастера
    expect(region.querySelectorAll('.lwz-step')).toHaveLength(5);
    await act(async () => release());
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Не удалось загрузить лабораторную работу');
    expect(alert).toHaveTextContent('trace-lab');
    await userEvent.setup({ delay: null }).click(within(alert).getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByDisplayValue(labDetail.title)).toBeInTheDocument();
    expect(container.querySelector('[aria-busy="true"]')).not.toBeInTheDocument();
});

it('offers an edit draft of this work only', async () => {
    localStorage.setItem('lab-wizard-draft:v1:lab-1', JSON.stringify({
        step: 'content', savedAt: '2026-12-04T10:00:00.000Z',
        state: { form: { title: 'Из черновика', block: 'Сети', maxPoints: '10', description: 'Новый текст' }, hints: [], flag: { hasFlag: false } },
    }));
    server.use(http.get(labApi, () => HttpResponse.json(labDetail)),
        http.get(`${API}/public/api/v1/teacher/laboratories/blocks`, () => HttpResponse.json([])));
    renderPage(<LabEditPage />, '/labs/:labId/edit', '/labs/lab-1/edit');
    const user = userEvent.setup({ delay: null });
    expect(await screen.findByText(/Есть несохранённый черновик/)).toBeInTheDocument();
    expect(screen.getByDisplayValue(labDetail.title)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Начать заново' }));
    expect(localStorage.getItem('lab-wizard-draft:v1:lab-1')).toBeNull();
    expect(screen.getByDisplayValue(labDetail.title)).toBeInTheDocument();
});

it('does not cut an old short description longer than 300 characters but blocks the step until it is shortened', async () => {
    let body: Record<string, unknown> | undefined;
    server.use(http.get(labApi, () => HttpResponse.json({ ...labDetail, shortDescription: 'а'.repeat(305) })),
        http.get(`${API}/public/api/v1/teacher/laboratories/blocks`, () => HttpResponse.json([])),
        http.put(labApi, async ({ request }) => { body = await request.json() as Record<string, unknown>; return new HttpResponse(null, { status: 204 }); }));
    renderPage(<LabEditPage />, '/labs/:labId/edit', '/labs/lab-1/edit');
    const user = userEvent.setup({ delay: null });
    await screen.findByDisplayValue(labDetail.title);
    const short = screen.getByLabelText('Краткое описание');
    expect(short).toHaveValue('а'.repeat(305));
    expect(screen.getByText('305/300')).toHaveClass('lwz-counter--over');
    await user.click(screen.getByRole('button', { name: /^Дальше/ }));
    expect(screen.getByText('Краткое описание — не длиннее 300 символов. Сократите текст')).toBeInTheDocument();
    expect(short).toHaveAttribute('aria-invalid', 'true');
    await user.type(short, '{Backspace}{Backspace}{Backspace}{Backspace}{Backspace}');
    expect(screen.getByText('300/300')).not.toHaveClass('lwz-counter--over');
    await toPreview(user);
    await user.click(screen.getByRole('button', { name: 'Сохранить изменения' }));
    expect(await screen.findByLabelText('Current route')).toHaveTextContent('/labs/lab-1');
    expect((body?.shortDescription as string).length).toBe(300);
});

describe('manual (методичка) on edit', () => {
    const manual = { id: 'm1', fileName: 'Методичка ЛР-5.pdf', contentType: 'application/pdf', sizeBytes: 2048, uploadedAtUtc: '2026-12-04T10:00:00Z' };
    const manualApi = `${labApi}/manual`;

    async function toContent(user: UserEvent) {
        await screen.findByDisplayValue(labDetail.title);
        await user.click(screen.getByRole('button', { name: /^Дальше/ }));
    }

    it('shows the saved file, keeps it when the text changes and does not touch the manual route', async () => {
        const calls: string[] = [];
        server.use(http.get(labApi, () => HttpResponse.json({ ...labDetail, manual })),
            http.get(`${API}/public/api/v1/teacher/laboratories/blocks`, () => HttpResponse.json([])),
            http.put(labApi, () => { calls.push('lab'); return new HttpResponse(null, { status: 204 }); }),
            http.all(manualApi, ({ request }) => { calls.push(request.method); return new HttpResponse(null, { status: 204 }); }));
        renderPage(<LabEditPage />, '/labs/:labId/edit', '/labs/lab-1/edit');
        const user = userEvent.setup({ delay: null });
        await toContent(user);
        expect(screen.getByText('Методичка ЛР-5.pdf')).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Заменить файл' })).toBeInTheDocument();
        for (let i = 0; i < 3; i++) await user.click(screen.getByRole('button', { name: /^Дальше/ }));
        expect(screen.getByText('методичка «Методичка ЛР-5.pdf»')).toBeInTheDocument();
        await user.click(screen.getByRole('button', { name: 'Сохранить изменения' }));
        expect(await screen.findByLabelText('Current route')).toHaveTextContent('/labs/lab-1');
        expect(calls).toEqual(['lab']);
    });

    it('replaces the file after saving the text, and removes it explicitly', async () => {
        const calls: string[] = [];
        server.use(http.get(labApi, () => HttpResponse.json({ ...labDetail, manual })),
            http.get(`${API}/public/api/v1/teacher/laboratories/blocks`, () => HttpResponse.json([])),
            http.put(labApi, () => { calls.push('lab'); return new HttpResponse(null, { status: 204 }); }),
            http.put(manualApi, async ({ request }) => {
                calls.push(`PUT ${((await request.formData()).get('file') as File).name}`);
                return HttpResponse.json({ ...manual, id: 'm2' });
            }));
        renderPage(<LabEditPage />, '/labs/:labId/edit', '/labs/lab-1/edit');
        // applyAccept: false — как выбор «Все файлы» в диалоге: проверка формата должна сработать сама
        const user = userEvent.setup({ delay: null, applyAccept: false });
        await toContent(user);
        // Неподходящий файл не принимается до отправки
        await user.upload(screen.getByLabelText('Методичка'), new File(['x'], 'screens.png', { type: 'image/png' }));
        expect(screen.getByRole('alert')).toHaveTextContent('Методичка — файл PDF или DOCX');
        await user.upload(screen.getByLabelText('Методичка'), new File(['%PDF-'], 'Новая редакция.pdf', { type: 'application/pdf' }));
        expect(screen.getByText('Новая редакция.pdf')).toBeInTheDocument();
        expect(screen.getByText('Будет загружена при сохранении')).toBeInTheDocument();
        for (let i = 0; i < 3; i++) await user.click(screen.getByRole('button', { name: /^Дальше/ }));
        await user.click(screen.getByRole('button', { name: 'Сохранить изменения' }));
        expect(await screen.findByLabelText('Current route')).toHaveTextContent('/labs/lab-1');
        expect(calls).toEqual(['lab', 'PUT Новая редакция.pdf']);
    });

    it('removes the manual and reports a failed manual change without losing the saved text', async () => {
        let deletes = 0;
        server.use(http.get(labApi, () => HttpResponse.json({ ...labDetail, manual })),
            http.get(`${API}/public/api/v1/teacher/laboratories/blocks`, () => HttpResponse.json([])),
            http.put(labApi, () => new HttpResponse(null, { status: 204 })),
            http.delete(manualApi, () => ++deletes === 1
                ? HttpResponse.json({ code: 'laboratory.archived', message: 'Работа в архиве' }, { status: 409 })
                : new HttpResponse(null, { status: 204 })));
        renderPage(<LabEditPage />, '/labs/:labId/edit', '/labs/lab-1/edit');
        const user = userEvent.setup({ delay: null });
        await toContent(user);
        await user.click(screen.getByRole('button', { name: 'Убрать методичку' }));
        expect(screen.getByText('«Методичка ЛР-5.pdf» будет убрана при сохранении')).toBeInTheDocument();
        for (let i = 0; i < 3; i++) await user.click(screen.getByRole('button', { name: /^Дальше/ }));
        expect(screen.getByText('без методички')).toBeInTheDocument();
        await user.click(screen.getByRole('button', { name: 'Сохранить изменения' }));
        expect(await screen.findByText(/Текст работы сохранён, но методичку изменить не удалось/)).toBeInTheDocument();
        await user.click(screen.getByRole('button', { name: 'Сохранить изменения' }));
        expect(await screen.findByLabelText('Current route')).toHaveTextContent('/labs/lab-1');
        expect(deletes).toBe(2);
    });
});
