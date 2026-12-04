import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import LabsPage from './LabsPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { setSession } from '../../test/helpers/session';

const base = { shortDescription: '', difficulty: 1, maxPoints: 150, earnedPoints: 0, isCompleted: false, flagSubmitted: false, deadlineAtUtc: null };
const labs = [
    { ...base, id: 'sql', title: 'SQL Workshop', block: 'Веб-безопасность', sortOrder: 1, status: 3, isCompleted: true, earnedPoints: 150, flagSubmitted: true, deadlineAtUtc: '2026-12-01T18:59:00Z' },
    { ...base, id: 'xss', title: 'XSS Workshop', block: 'Веб-безопасность', sortOrder: 2, status: 0, difficulty: 2, maxPoints: 200, deadlineAtUtc: '2026-12-12T18:59:00Z' },
    { ...base, id: 'bof', title: 'Buffer Overflow Basics', block: 'Бинарная эксплуатация', sortOrder: 1, status: 4, difficulty: 3, maxPoints: 400, deadlineAtUtc: '2026-12-05T18:59:00Z' },
    { ...base, id: 'net', title: 'Network Sniffing', block: 'Сетевая безопасность', sortOrder: 1, status: 2, maxPoints: 1 },
];

function mockList(items: object[] = labs) {
    server.use(
        http.get(`${API}/public/api/v1/laboratories`, () => HttpResponse.json({ items })),
        http.get(`${API}/public/api/v1/laboratories/progress/my`, () => HttpResponse.json({ totalLaboratories: items.length, completedLaboratories: 1 })),
    );
}

describe('StudentLabs (CB-23)', () => {
    beforeEach(() => {
        setSession('student');
        // Подменяем только часы: таймеры MSW и userEvent остаются настоящими
        vi.useFakeTimers({ toFake: ['Date'] });
        vi.setSystemTime(new Date('2026-12-10T09:00:00Z'));
    });
    afterEach(() => vi.useRealTimers());

    it('shows status, difficulty, points and the deadline of every lab', async () => {
        mockList();
        renderPage(<LabsPage />, '/labs');
        const sql = await screen.findByRole('link', { name: /SQL Workshop/ });
        expect(sql).toHaveTextContent('Флаг сдан');
        expect(sql).toHaveTextContent('150 / 150 баллов');
        // Выполненная работа: срок упомянут без подсветки, даже если он уже прошёл
        expect(within(sql).getByText(/^до 1 дек\.$/)).toHaveClass('labs-tone--muted');

        const xss = screen.getByRole('link', { name: /XSS Workshop/ });
        expect(xss).toHaveTextContent('Не начата');
        expect(xss).toHaveTextContent('Средняя');
        expect(within(xss).getByText('до 12 дек. · осталось 3 дня')).toHaveClass('labs-tone--warning');

        const bof = screen.getByRole('link', { name: /Buffer Overflow/ });
        expect(bof).toHaveTextContent('Нужны правки');
        expect(bof).toHaveClass('labs-item--overdue');
        expect(within(bof).getByText('Срок прошёл 5 дек.')).toHaveClass('labs-tone--danger');
        expect(within(bof).getByText(/Срок прошёл/).tagName).toBe('TIME');

        const net = screen.getByRole('link', { name: /Network Sniffing/ });
        expect(net).toHaveTextContent('Отчёт на проверке');
        expect(net).toHaveTextContent('1 балл');
        expect(screen.getByText('4 работы · 1 выполнено')).toBeInTheDocument();
        expect(screen.getAllByRole('heading').map(h => h.textContent))
            .toEqual(['Бинарная эксплуатация', 'Веб-безопасность', 'Сетевая безопасность']);
    });

    it('searches by title and block, keeps the query in the address and resets it', async () => {
        mockList();
        renderPage(<LabsPage />, '/labs');
        const user = userEvent.setup();
        const search = await screen.findByRole('searchbox', { name: 'Найти лабораторную' });
        await user.type(search, 'workshop');
        expect(screen.getAllByRole('link')).toHaveLength(2);
        expect(screen.queryByRole('heading', { name: 'Бинарная эксплуатация' })).not.toBeInTheDocument();

        await user.clear(search);
        await user.type(search, 'сетевая');
        expect(screen.getAllByRole('link').map(link => link.textContent)).toEqual([expect.stringContaining('Network Sniffing')]);

        await user.clear(search);
        await user.type(search, 'kerberos');
        expect(screen.getByText('По запросу «kerberos» ничего не нашлось')).toBeInTheDocument();
        await user.click(screen.getByRole('button', { name: 'Сбросить поиск' }));
        expect(search).toHaveValue('');
        expect(screen.getAllByRole('link')).toHaveLength(4);
    });

    it('restores the search from the address after coming back', async () => {
        mockList();
        renderPage(<LabsPage />, '/labs', '/labs?q=buffer');
        expect(await screen.findByRole('searchbox')).toHaveValue('buffer');
        expect(screen.getAllByRole('link')).toHaveLength(1);
    });

    it('explains an empty list without a search box', async () => {
        mockList([]);
        renderPage(<LabsPage />, '/labs');
        expect(await screen.findByText('Лабораторные работы не найдены')).toBeInTheDocument();
        expect(screen.getByText(/Когда преподаватель откроет работу/)).toBeInTheDocument();
        expect(screen.queryByRole('searchbox')).not.toBeInTheDocument();
    });

    it('shows a skeleton first and retries a failed list', async () => {
        let calls = 0;
        server.use(
            http.get(`${API}/public/api/v1/laboratories`, () => (++calls === 1
                ? HttpResponse.json({ code: 'server.internal_error', message: 'x', traceId: 'trace-7' }, { status: 500 })
                : HttpResponse.json({ items: labs }))),
            http.get(`${API}/public/api/v1/laboratories/progress/my`, () => HttpResponse.json({ totalLaboratories: 4, completedLaboratories: 1 })),
        );
        renderPage(<LabsPage />, '/labs');
        expect(screen.getByRole('status', { name: 'Загружаем лабораторные' })).toBeInTheDocument();
        const alert = await screen.findByRole('alert');
        expect(alert).toHaveTextContent('Не удалось загрузить список работ');
        expect(alert).toHaveTextContent('trace-7');
        await userEvent.setup().click(within(alert).getByRole('button', { name: 'Повторить' }));
        expect(await screen.findByRole('link', { name: /SQL Workshop/ })).toBeInTheDocument();
        expect(screen.queryByRole('alert')).not.toBeInTheDocument();
        expect(calls).toBe(2);
    });
});
