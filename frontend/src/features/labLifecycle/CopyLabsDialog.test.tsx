import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { http, HttpResponse } from 'msw';
import { API, server } from '../../test/mocks/server';
import { setSession } from '../../test/helpers/session';
import CopyLabsDialog, { type CopySource } from './CopyLabsDialog';

const BASE = `${API}/public/api/v1/teacher/laboratories`;
const network = { title: 'Сети', id: 'lab-1', deadlineAtUtc: '2026-12-20T10:00:00Z', hasFlag: false } satisfies CopySource;
const personal = { title: 'Флаги', id: 'lab-2', deadlineAtUtc: null, hasFlag: true, flagMode: 1 } satisfies CopySource;

function renderDialog(sources: CopySource[]) {
    const props = { onClose: vi.fn(), onCopied: vi.fn(), onOpenCopy: vi.fn() };
    render(<CopyLabsDialog sources={sources} {...props} />);
    return props;
}

beforeEach(() => {
    setSession('teacher');
    server.use(http.get(`${API}/public/api/v1/teacher/groups`, () => HttpResponse.json([{ id: 'g1', name: 'РИ-101' }])));
});

describe('CopyLabsDialog', () => {
    it('copies one work with a year shift by default and offers to open the copy', async () => {
        let body: Record<string, unknown> = {}; let key: string | null = null;
        server.use(http.post(`${BASE}/lab-1/copy`, async ({ request }) => {
            body = await request.json() as Record<string, unknown>; key = request.headers.get('Idempotency-Key');
            return HttpResponse.json({ id: 'copy-1', sourceLaboratoryId: 'lab-1', title: 'Сети (2027/28)', isPublished: false, deadlineAtUtc: '2027-12-19T10:00:00Z' });
        }));
        const props = renderDialog([network]);
        const user = userEvent.setup();
        expect(screen.getByRole('dialog', { name: 'Скопировать в новый период' })).toBeInTheDocument();
        expect(screen.getByLabelText('Название копии')).toHaveFocus();
        await user.type(screen.getByLabelText('Подпись периода'), '2027/28');
        expect(screen.getByLabelText('Название копии')).toHaveAttribute('placeholder', 'Сети (2027/28)');
        expect(screen.getByRole('radio', { name: 'Сдвинуть срок' })).toBeChecked();
        expect(screen.getByLabelText('На сколько дней')).toHaveValue('364');
        expect(screen.queryByText('Секрет персонального флага')).not.toBeInTheDocument();
        await user.click(screen.getByRole('button', { name: 'Скопировать' }));
        expect(await screen.findByRole('dialog', { name: 'Создана копия «Сети (2027/28)»' })).toBeInTheDocument();
        expect(screen.getByText(/черновиком/)).toBeInTheDocument();
        expect(body).toEqual({ groupIds: [], deadlineAtUtc: null, shiftDays: 364, periodLabel: '2027/28', publish: false, flagSecret: 0, title: null });
        expect(key).toMatch(/^[A-Za-z0-9-]{1,64}$/);
        expect(props.onCopied).toHaveBeenCalledTimes(1);
        await user.click(screen.getByRole('button', { name: 'Открыть копию' }));
        expect(props.onOpenCopy).toHaveBeenCalledWith('copy-1');
    }, 15_000); // длинный сценарий (ввод, календарь, два окна) под полным прогоном выходит за 5 с — тот же лимит, что у CI с покрытием

    it('validates the shift and the date on the client without a request', async () => {
        renderDialog([network]);
        const user = userEvent.setup();
        await user.clear(screen.getByLabelText('На сколько дней'));
        await user.type(screen.getByLabelText('На сколько дней'), '0');
        await user.click(screen.getByRole('button', { name: 'Скопировать' }));
        expect(screen.getByLabelText('На сколько дней')).toHaveAccessibleDescription(/целое число от 1 до 3650/);
        await user.click(screen.getByRole('radio', { name: 'Новая дата' }));
        await user.click(screen.getByRole('button', { name: 'Скопировать' }));
        expect(screen.getByText('Выберите дату')).toBeInTheDocument();
        await user.type(screen.getByRole('textbox', { name: 'Дата и время' }), '010120011000');
        expect(screen.getByRole('textbox', { name: 'Дата и время' })).toHaveValue('01.01.2001, 10:00');
        await user.click(screen.getByRole('button', { name: 'Скопировать' }));
        expect(screen.getByText('Дата уже прошла — выберите будущую')).toBeInTheDocument();
    });

    it('shows a server deadline error next to the field and keeps the form', async () => {
        server.use(http.post(`${BASE}/lab-1/copy`, () => HttpResponse.json(
            { code: 'laboratory_copy.deadline_past', message: 'raw', traceId: 't' }, { status: 400 })));
        renderDialog([network]);
        const user = userEvent.setup();
        await user.type(screen.getByLabelText('Название копии'), 'Новая');
        await user.click(screen.getByRole('button', { name: 'Скопировать' }));
        expect(await screen.findByText(/Новый срок уже прошёл/)).toBeInTheDocument();
        expect(screen.getByLabelText('На сколько дней')).toHaveAttribute('aria-invalid', 'true');
        expect(screen.getByLabelText('Название копии')).toHaveValue('Новая');
        expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    });

    it('points a foreign group refusal to the group picker', async () => {
        server.use(http.post(`${BASE}/lab-1/copy`, () => HttpResponse.json(
            { code: 'laboratory.groups_forbidden', message: 'raw', traceId: 't' }, { status: 403 })));
        renderDialog([network]);
        const user = userEvent.setup();
        await user.click(screen.getByRole('button', { name: 'Скопировать' }));
        expect(await screen.findByText('Можно выбрать только свои группы. Обновите список групп')).toBeInTheDocument();
    });

    it('retries after a lost connection with the same idempotency key', async () => {
        const keys: (string | null)[] = [];
        server.use(http.post(`${BASE}/lab-1/copy`, ({ request }) => {
            keys.push(request.headers.get('Idempotency-Key'));
            return keys.length === 1 ? HttpResponse.error()
                : HttpResponse.json({ id: 'copy-1', sourceLaboratoryId: 'lab-1', title: 'Сети (копия)', isPublished: true, deadlineAtUtc: null });
        }));
        renderDialog([{ ...network, deadlineAtUtc: null }]);
        const user = userEvent.setup();
        expect(screen.getByRole('radio', { name: 'Без срока' })).toBeChecked();
        await user.click(screen.getByLabelText('Опубликовать сразу'));
        await user.click(screen.getByRole('button', { name: 'Скопировать' }));
        const alert = await screen.findByRole('alert');
        expect(alert).toHaveTextContent('Нет связи с сервером');
        await user.click(within(alert).getByRole('button', { name: 'Повторить' }));
        expect(await screen.findByText('Без срока сдачи')).toBeInTheDocument();
        expect(screen.getByText(/Опубликована/)).toBeInTheDocument();
        expect(keys).toHaveLength(2);
        expect(keys[0]).toBe(keys[1]);
    });

    it('copies several works, asks about the personal flag secret and reports failures', async () => {
        let body: Record<string, unknown> = {};
        server.use(http.post(`${BASE}/copy`, async ({ request }) => {
            body = await request.json() as Record<string, unknown>;
            return HttpResponse.json({ copied: 1, failed: 1, isPublished: false, items: [
                { sourceLaboratoryId: 'lab-1', sourceTitle: 'Сети', isCopied: true, laboratoryId: 'c1', title: 'Сети (копия)', deadlineAtUtc: null, errorCode: null, errorMessage: null },
                { sourceLaboratoryId: 'lab-2', sourceTitle: 'Флаги', isCopied: false, laboratoryId: null, title: null, deadlineAtUtc: null,
                    errorCode: 'laboratory_copy.deadline_past', errorMessage: 'raw' },
            ] });
        }));
        const props = renderDialog([network, personal]);
        const user = userEvent.setup();
        expect(screen.getByRole('dialog', { name: 'Скопировать работы: 2' })).toBeInTheDocument();
        expect(screen.queryByLabelText('Название копии')).not.toBeInTheDocument();
        expect(screen.getByRole('radio', { name: /Новый — флаги прошлого периода/ })).toBeChecked();
        await user.click(screen.getByRole('radio', { name: /Тот же/ }));
        await user.click(screen.getByRole('button', { name: 'Группы Все группы' }));
        await user.click(await screen.findByRole('option', { name: 'РИ-101' }));
        // Escape закрывает список групп, а не окно копирования
        await user.keyboard('{Escape}');
        expect(screen.queryByRole('listbox')).not.toBeInTheDocument();
        expect(screen.getByRole('dialog', { name: 'Скопировать работы: 2' })).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Группы РИ-101' })).toHaveFocus();
        await user.click(screen.getByRole('button', { name: 'Скопировать' }));
        expect(await screen.findByRole('dialog', { name: 'Скопировано: 1. Ошибок: 1' })).toBeInTheDocument();
        expect(screen.getByRole('listitem')).toHaveTextContent('Флаги — Новый срок уже прошёл');
        expect(body).toMatchObject({ laboratoryIds: ['lab-1', 'lab-2'], groupIds: ['g1'], flagSecret: 1, shiftDays: 364 });
        expect(props.onCopied).toHaveBeenCalledTimes(1);
        await user.click(screen.getByRole('button', { name: 'Готово' }));
        expect(props.onClose).toHaveBeenCalled();
    });
});
