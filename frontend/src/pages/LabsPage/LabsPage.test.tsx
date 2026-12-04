import { render, screen } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { http, HttpResponse } from 'msw';
import LabsPage from './LabsPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { setSession, tokenFor } from '../../test/helpers/session';

const lab = { id: 'lab-1', title: 'Основы сетей', shortDescription: 'Практика', difficulty: 1, block: 'Сети', maxPoints: 10, earnedPoints: 0, status: 0, isCompleted: false, sortOrder: 1, isPublished: true };

describe('LabsPage', () => {
    it('loads student labs with authorization and opens a lab', async () => {
        setSession();
        let authorization: string | null = null;
        let params = '';
        server.use(
            http.get(`${API}/public/api/v1/laboratories`, ({ request }) => {
                authorization = request.headers.get('Authorization');
                params = new URL(request.url).search;
                return HttpResponse.json({ items: [lab] });
            }),
            http.get(`${API}/public/api/v1/laboratories/progress/my`, () => HttpResponse.json({ totalLaboratories: 1, completedLaboratories: 0 })),
        );
        renderPage(<LabsPage />, '/labs');
        expect(screen.getAllByRole('status').length).toBeGreaterThan(0);
        const link = await screen.findByRole('link', { name: /Основы сетей/ });
        expect(screen.getByText('1 работа · 0 выполнено')).toBeInTheDocument();
        expect(authorization).toBe(`Bearer ${tokenFor()}`);
        expect(new URLSearchParams(params).get('pageSize')).toBe('100');
        expect(screen.queryByRole('button', { name: /Создать/ })).not.toBeInTheDocument();
        await userEvent.setup().click(link);
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/labs/lab-1');
    });
    it('shows an empty student list', async () => {
        setSession();
        server.use(
            http.get(`${API}/public/api/v1/laboratories`, () => HttpResponse.json({ items: [] })),
            http.get(`${API}/public/api/v1/laboratories/progress/my`, () => HttpResponse.json({ totalLaboratories: 0, completedLaboratories: 0 })),
        );
        renderPage(<LabsPage />, '/labs');
        expect(await screen.findByText('Лабораторные работы не найдены')).toBeInTheDocument();
    });
});

function teacherData(labs: typeof lab[] = []) {
    setSession('teacher');
    server.use(
        http.get(`${API}/public/api/v1/teacher/laboratories`, () => HttpResponse.json({ items: labs })),
    );
}

describe('reports moved to the review queue', () => {
    it.each([
        ['/labs?tab=reports&status=4&group=%D0%A0%D0%98-101', '/teacher/reports?tab=accepted&group=%D0%A0%D0%98-101'],
        ['/labs?tab=reports&status=pending&q=%D0%98%D0%B2%D0%B0%D0%BD', '/teacher/reports?q=%D0%98%D0%B2%D0%B0%D0%BD'],
        ['/labs?tab=reports&status=3', '/teacher/reports?tab=revision'],
    ])('sends the old reports tab address %s to the queue with the same filters', async (from, to) => {
        teacherData();
        function Destination() {
            const location = useLocation();
            return <output aria-label="Queue">{location.pathname + location.search}</output>;
        }
        window.history.replaceState({}, '', from);
        render(<MemoryRouter initialEntries={[from]}>
            <Routes>
                <Route path="/labs" element={<LabsPage />} />
                <Route path="/teacher/reports" element={<Destination />} />
            </Routes>
        </MemoryRouter>);
        expect(await screen.findByLabelText('Queue')).toHaveTextContent(decodeURIComponent(to).replace(/\?.*/, ''));
        expect(decodeURIComponent(screen.getByLabelText('Queue').textContent ?? '')).toBe(decodeURIComponent(to));
    });

    it('links the teacher from the lab list to the review queue instead of a duplicate tab', async () => {
        teacherData([lab]);
        renderPage(<LabsPage />, '/labs');
        await userEvent.setup().click(await screen.findByRole('button', { name: /в разделе «Проверка»/ }));
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/teacher/reports');
    });
});

describe('laboratory lists', () => {
    it('groups student labs alphabetically and sorts within each block', async () => {
        setSession();
        server.use(
            http.get(`${API}/public/api/v1/laboratories`, () => HttpResponse.json({
                items: [
                    { ...lab, id: 'second', title: 'Вторая', sortOrder: 2 },
                    { ...lab, id: 'first', title: 'Первая', sortOrder: 1, isCompleted: true, earnedPoints: 7 },
                    { ...lab, id: 'unassigned', title: 'Без раздела', block: '', difficulty: 3 },
                    { ...lab, id: 'other', title: 'Алгоритмы', block: 'Алгоритмы', difficulty: 2 },
                ]
            })),
            http.get(`${API}/public/api/v1/laboratories/progress/my`, () => HttpResponse.json({ totalLaboratories: 4, completedLaboratories: 1 })),
        );
        renderPage(<LabsPage />, '/labs');
        await screen.findByRole('link', { name: /Первая/ });
        // Заглавные буквы — оформление (CSS), в тексте заголовка — название блока как есть
        expect(screen.getAllByRole('heading').map(h => h.textContent)).toEqual(['Алгоритмы', 'Без блока', 'Сети']);
        expect(screen.getAllByRole('link').map(b => b.textContent)).toEqual([
            expect.stringContaining('Алгоритмы'), expect.stringContaining('Без раздела'),
            expect.stringContaining('Первая'), expect.stringContaining('Вторая'),
        ]);
        expect(screen.getByRole('link', { name: /Первая/ })).toHaveTextContent('7 / 10 баллов');
        expect(screen.getByText('4 работы · 1 выполнено')).toBeInTheDocument();
    });
    it('sorts teacher labs by order then title and displays publication state', async () => {
        teacherData([
            { ...lab, id: 'b', title: 'Бета', sortOrder: 2 },
            { ...lab, id: 'a', title: 'Альфа', sortOrder: 2, isPublished: false },
            { ...lab, id: 'c', title: 'Гамма', sortOrder: 1 },
        ]);
        renderPage(<LabsPage />, '/labs');
        await screen.findByRole('button', { name: /Альфа/ });
        const cards = screen.getAllByRole('button').filter(b => /Альфа|Бета|Гамма/.test(b.textContent ?? ''));
        expect(cards.map(b => b.textContent)).toEqual([
            expect.stringContaining('Гамма'), expect.stringContaining('Альфа'), expect.stringContaining('Бета'),
        ]);
        expect(cards[1]).toHaveTextContent('Черновик');
        expect(cards[0]).toHaveTextContent('Опубликована');
        await userEvent.setup().click(cards[1]);
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/labs/a');
    });
    it('opens creation from the empty teacher list', async () => {
        teacherData();
        renderPage(<LabsPage />, '/labs');
        expect(await screen.findByText('Лабораторных работ ещё нет. Создайте первую!')).toBeInTheDocument();
        await userEvent.setup().click(screen.getByRole('button', { name: '+ Создать лабораторную' }));
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/labs/create');
    });
});

it.each(['labs', 'progress', 'both'])('preserves available student data when %s fails', async failing => {
    setSession();
    server.use(http.get(`${API}/public/api/v1/laboratories`, () => failing === 'progress' ? HttpResponse.json({ items: [lab] }) : HttpResponse.error()),
        http.get(`${API}/public/api/v1/laboratories/progress/my`, () => failing === 'labs' ? HttpResponse.json({ totalLaboratories: 1, completedLaboratories: 0 }) : HttpResponse.error()));
    renderPage(<LabsPage />);
    // CB-23: сбой списка — ошибка с «Повторить», сбой одной сводки — короткая заметка над актуальным списком
    if (failing === 'progress') {
        expect(await screen.findByText(/Не удалось загрузить сводку прогресса/)).toBeInTheDocument();
        expect(screen.getByRole('link', { name: /Основы сетей/ })).toBeInTheDocument();
    } else {
        expect(await screen.findByRole('alert')).toHaveTextContent('Не удалось загрузить список работ');
        expect(screen.getByRole('button', { name: 'Повторить' })).toBeInTheDocument();
    }
    if (failing === 'labs') expect(screen.getByText('1 работа · 0 выполнено')).toBeInTheDocument();
    expect(screen.queryByText('Загрузка...')).not.toBeInTheDocument();
});
it('shows the teacher lab list error with a retry', async () => {
    setSession('teacher');
    server.use(http.get(`${API}/public/api/v1/teacher/laboratories`, () => HttpResponse.error()));
    renderPage(<LabsPage />);
    expect(await screen.findByRole('alert')).toBeInTheDocument();
});
