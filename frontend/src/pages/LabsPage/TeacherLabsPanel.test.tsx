import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeAll, beforeEach, describe, expect, it } from 'vitest';
import { http, HttpResponse } from 'msw';
import LabsPage from './LabsPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { setSession } from '../../test/helpers/session';
import type { TeacherLabListItem } from './useTeacherLabs';

// Ленивые диалоги CB-21 грузятся заранее: иначе под полным прогоном модуль компилируется внутри теста дольше его лимита
beforeAll(async () => {
    await Promise.all([
        import('../../features/labLifecycle/CopyLabsDialog'),
        import('../../features/labLifecycle/LabActionDialog'),
    ]);
}, 30_000);

// Окно копирования грузится лениво вместе с календарём выбора даты: под сбором покрытия это дольше секунды
const LAZY_DIALOG = { timeout: 10_000 };

const BASE = `${API}/public/api/v1/teacher/laboratories`;
const lab: Omit<TeacherLabListItem, 'archivedAtUtc'> & { archivedAtUtc: string | null } = {
    id: 'lab-1', title: 'Основы сетей', shortDescription: 'Практика', difficulty: 1, block: 'Сети', maxPoints: 10, hasFlag: false,
    isPublished: true, sortOrder: 1, deadlineAtUtc: '2026-12-20T10:00:00Z', archivedAtUtc: null, sourceLaboratoryId: null,
    createDateUtc: '2026-01-01T00:00:00Z', updateDateUtc: null,
};
const archivedLab = { ...lab, id: 'old-1', title: 'Сети 2025', archivedAtUtc: '2026-06-30T00:00:00Z' };

type Lab = typeof lab;

function teacherLabs(active: Lab[], archived: Lab[] = [], params: URLSearchParams[] = []) {
    setSession('teacher');
    server.use(
        http.get(BASE, ({ request }) => {
            const search = new URL(request.url).searchParams;
            params.push(search);
            const items = search.get('archived') === 'true' ? archived : active;
            return HttpResponse.json({ items, totalCount: items.length, page: 1, pageSize: 100 });
        }),
    );
}

beforeEach(() => {
    server.use(http.get(`${API}/public/api/v1/teacher/groups`, () => HttpResponse.json([{ id: 'g1', name: 'РИ-101' }])));
});

describe('teacher laboratories: archive and copy', () => {
    it('switches to the archive with a separate request and offers restore and delete there', async () => {
        const params: URLSearchParams[] = [];
        teacherLabs([lab], [archivedLab], params);
        renderPage(<LabsPage />, '/labs');
        const user = userEvent.setup();
        const card = (await screen.findByRole('button', { name: /Основы сетей/ })).closest('article')!;
        expect(within(card).getByRole('button', { name: 'В архив' })).toHaveAccessibleDescription('Основы сетей');
        expect(within(card).queryByRole('button', { name: 'Удалить' })).not.toBeInTheDocument();
        expect(card).toHaveTextContent('Срок 20.12.2026');
        expect(params[0].get('archived')).toBeNull();

        await user.click(screen.getByRole('button', { name: 'Архив' }));
        expect(screen.getByRole('button', { name: 'Архив' })).toHaveAttribute('aria-pressed', 'true');
        const archivedCard = (await screen.findByRole('button', { name: /Сети 2025/ })).closest('article')!;
        expect(archivedCard).toHaveTextContent('В архиве с 30.06.2026');
        expect(within(archivedCard).getByRole('button', { name: 'Вернуть' })).toBeInTheDocument();
        expect(within(archivedCard).getByRole('button', { name: 'Удалить' })).toBeInTheDocument();
        expect(params.at(-1)?.get('archived')).toBe('true');
        // Вкладка отчётов ушла в «Проверку»: заголовок списка — не кнопка, счётчик активных прежний
        expect(screen.getByText('Мои лабораторные')).toHaveTextContent('1');
    });

    it('shows a friendly empty archive', async () => {
        teacherLabs([lab], []);
        renderPage(<LabsPage />, '/labs');
        const user = userEvent.setup();
        await screen.findByRole('button', { name: /Основы сетей/ });
        await user.click(screen.getByRole('button', { name: 'Архив' }));
        expect(await screen.findByText(/В архиве пусто/)).toBeInTheDocument();
    });

    it('archives after confirmation, reports it and reloads the list', async () => {
        let archived = false;
        setSession('teacher');
        server.use(
            http.get(BASE, () => HttpResponse.json({ items: archived ? [] : [lab], totalCount: archived ? 0 : 1 })),
                http.post(`${BASE}/lab-1/archive`, () => { archived = true; return HttpResponse.json({ id: 'lab-1', isArchived: true, archivedAtUtc: '2026-12-01T00:00:00Z' }); }),
        );
        renderPage(<LabsPage />, '/labs');
        const user = userEvent.setup();
        const card = (await screen.findByRole('button', { name: /Основы сетей/ })).closest('article')!;
        await user.click(within(card).getByRole('button', { name: 'В архив' }));
        const dialog = await screen.findByRole('alertdialog', { name: 'Отправить в архив?' });
        await user.click(within(dialog).getByRole('button', { name: 'В архив' }));
        expect(await screen.findByRole('status')).toHaveTextContent('«Основы сетей» в архиве. Отчёты и оценки сохранены');
        expect(await screen.findByText('Лабораторных работ ещё нет. Создайте первую!')).toBeInTheDocument();
        expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
    });

    it('cancels deletion without a request', async () => {
        teacherLabs([], [archivedLab]);
        renderPage(<LabsPage />, '/labs');
        const user = userEvent.setup();
        await screen.findByText('Лабораторных работ ещё нет. Создайте первую!');
        await user.click(screen.getByRole('button', { name: 'Архив' }));
        await user.click(await screen.findByRole('button', { name: 'Удалить' }));
        await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Отмена' }));
        expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
        expect(screen.getByRole('button', { name: /Сети 2025/ })).toBeInTheDocument();
    });

    it('copies selected works in bulk and opens a single copy from its card', async () => {
        let bulkBody: Record<string, unknown> = {};
        teacherLabs([lab, { ...lab, id: 'lab-2', title: 'Linux', sortOrder: 2, deadlineAtUtc: null }]);
        server.use(
            http.post(`${BASE}/copy`, async ({ request }) => {
                bulkBody = await request.json() as Record<string, unknown>;
                return HttpResponse.json({ copied: 2, failed: 0, isPublished: false, items: [] });
            }),
            http.post(`${BASE}/lab-1/copy`, () => HttpResponse.json({ id: 'copy-1', sourceLaboratoryId: 'lab-1', title: 'Основы сетей (копия)', isPublished: false, deadlineAtUtc: null })),
        );
        renderPage(<LabsPage />, '/labs');
        const user = userEvent.setup();
        await screen.findByRole('button', { name: /Основы сетей/ });
        await user.click(screen.getByRole('checkbox', { name: 'Выбрать «Основы сетей»' }));
        await user.click(screen.getByRole('checkbox', { name: 'Выбрать «Linux»' }));
        const bar = screen.getByRole('region', { name: 'Выбрано: 2' });
        expect(screen.getByRole('checkbox', { name: 'Выбрать все' })).toBeChecked();
        await user.click(within(bar).getByRole('button', { name: 'Скопировать выбранные' }));
        const dialog = await screen.findByRole('dialog', { name: 'Скопировать работы: 2' }, LAZY_DIALOG);
        await user.click(within(dialog).getByRole('button', { name: 'Скопировать' }));
        expect(await screen.findByRole('dialog', { name: 'Скопировано: 2. Ошибок: 0' })).toBeInTheDocument();
        expect(bulkBody).toMatchObject({ laboratoryIds: ['lab-1', 'lab-2'], shiftDays: 364 });
        await user.click(screen.getByRole('button', { name: 'Готово' }));
        expect(screen.queryByRole('region', { name: /Выбрано/ })).not.toBeInTheDocument();

        const card = screen.getByRole('button', { name: /Основы сетей/ }).closest('article')!;
        await user.click(within(card).getByRole('button', { name: 'Скопировать' }));
        const single = await screen.findByRole('dialog', { name: 'Скопировать в новый период' }, LAZY_DIALOG);
        await user.click(within(single).getByRole('button', { name: 'Скопировать' }));
        await user.click(await screen.findByRole('button', { name: 'Открыть копию' }));
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/labs/copy-1');
    }, 15_000); // дважды ждёт ленивый диалог (LAZY_DIALOG) — под полной нагрузкой 5 с не хватает

    it('retries a failed list load and loads the next page', async () => {
        let calls = 0;
        setSession('teacher');
        server.use(
            http.get(BASE, ({ request }) => {
                calls += 1;
                if (calls === 1) return HttpResponse.json({ code: 'server.internal_error', message: 'x', traceId: 't-5' }, { status: 500 });
                const page = new URL(request.url).searchParams.get('page');
                return HttpResponse.json(page === '2'
                    ? { items: [{ ...lab, id: 'lab-2', title: 'Linux' }], totalCount: 2 }
                    : { items: [lab], totalCount: 2 });
            }),
            );
        renderPage(<LabsPage />, '/labs');
        const user = userEvent.setup();
        const alert = await screen.findByRole('alert');
        expect(alert).toHaveTextContent('Не удалось загрузить лабораторные');
        expect(alert).toHaveTextContent('t-5');
        await user.click(within(alert).getByRole('button', { name: 'Повторить' }));
        await screen.findByRole('button', { name: /Основы сетей/ });
        await user.click(screen.getByRole('button', { name: 'Показать ещё' }));
        expect(await screen.findByRole('button', { name: /Linux/ })).toBeInTheDocument();
        expect(screen.queryByRole('button', { name: 'Показать ещё' })).not.toBeInTheDocument();
    });
});
