import { render, screen, within } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it, vi } from 'vitest';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import App from './App';
import { AppLayout } from './components/AppLayout/AppLayout';
import { API, server } from './test/mocks/server';
import { setSession } from './test/helpers/session';
import { stubViewport } from './test/helpers/viewport';
import { isMobileReady, isStudentLabSubscreen } from './utils/mobileReady';

// Колокольчик открывает WebSocket — в этих тестах важна только раскладка
vi.mock('./features/notifications/useNotifications', () => ({
    useNotifications: () => ({
        notifications: [], loading: false, unreadCount: 0, markAllRead: vi.fn(), latestToast: null, dismissToast: vi.fn(),
    }),
}));

const DESKTOP_ONLY = 'Этот раздел открывается на компьютере';
const lab = { id: 'lab-1', title: 'SQL Workshop', shortDescription: '', difficulty: 1, block: 'Веб', maxPoints: 150, earnedPoints: 0, status: 0, isCompleted: false, sortOrder: 1 };

function openApp(path: string) {
    window.history.replaceState({}, '', path);
    return render(<App />);
}

function mockStudentList() {
    server.use(
        http.get(`${API}/public/api/v1/laboratories`, () => HttpResponse.json({ items: [lab] })),
        http.get(`${API}/public/api/v1/laboratories/progress/my`, () => HttpResponse.json({ totalLaboratories: 1, completedLaboratories: 0 })),
    );
}

describe('mobile routes by role (CB-23)', () => {
    it('opens the student lab path on phones and keeps teacher screens desktop-only', () => {
        for (const path of ['/labs', '/labs/lab-1', '/labs/lab-1/report', '/more']) {
            expect(isMobileReady(path, 'student')).toBe(true);
            expect(isMobileReady(path, 'teacher')).toBe(false);
            expect(isMobileReady(path, 'admin')).toBe(false);
            expect(isMobileReady(path)).toBe(false);
        }
        expect(isMobileReady('/labs/create', 'student')).toBe(false);
        expect(isMobileReady('/labs/lab-1/edit', 'student')).toBe(false);
        expect(isMobileReady('/teacher/reports/r-1', 'teacher')).toBe(false);
        expect(isMobileReady('/dashboard', 'teacher')).toBe(true);
        expect(isStudentLabSubscreen('/labs/lab-1')).toBe(true);
        expect(isStudentLabSubscreen('/labs/lab-1/report')).toBe(true);
        expect(isStudentLabSubscreen('/labs')).toBe(false);
        expect(isStudentLabSubscreen('/labs/create')).toBe(false);
    });

    it.each(['teacher', 'admin'])('shows the desktop-only screen to a %s on a phone', role => {
        setSession(role);
        stubViewport({ phone: true });
        for (const path of ['/labs', '/labs/lab-1', '/labs/lab-1/report']) {
            const { unmount } = openApp(path);
            expect(screen.getByRole('heading', { name: DESKTOP_ONLY })).toBeInTheDocument();
            unmount();
        }
    });

    it('gives a student on a phone the lab list with the bottom navigation instead of the burger', async () => {
        setSession('student');
        stubViewport({ phone: true });
        mockStudentList();
        openApp('/labs');
        expect(await screen.findByRole('link', { name: /SQL Workshop/ })).toBeInTheDocument();
        expect(screen.queryByRole('heading', { name: DESKTOP_ONLY })).not.toBeInTheDocument();
        const nav = screen.getByRole('navigation', { name: 'Основные разделы' });
        expect(within(nav).getByRole('link', { current: 'page' })).toHaveTextContent('Лабораторные');
        expect(document.querySelector('.layout')).toHaveClass('layout--student-phone');
    });

    it('keeps the burger for a teacher on a phone and for everyone on a wide screen', () => {
        setSession('teacher');
        stubViewport({ phone: true });
        const page = () => render(<MemoryRouter initialEntries={['/dashboard']}><Routes>
            <Route element={<AppLayout />}><Route path="/dashboard" element={<p>Главная страница</p>} /></Route>
        </Routes></MemoryRouter>);
        const { unmount } = page();
        expect(screen.queryByRole('navigation', { name: 'Основные разделы' })).not.toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Открыть меню' })).toBeInTheDocument();
        expect(document.querySelector('.layout')).not.toHaveClass('layout--student-phone');
        unmount();

        // Планшет и десктоп: ширина больше телефонной — у студента тоже бургер
        setSession('student');
        stubViewport({ phone: false, touch: true });
        page();
        expect(screen.queryByRole('navigation', { name: 'Основные разделы' })).not.toBeInTheDocument();
        expect(document.querySelector('.layout')?.className).toBe('layout');
    });

    it('leaves the wide-screen layout unchanged for a student', async () => {
        setSession('student');
        stubViewport({ phone: false });
        mockStudentList();
        openApp('/labs');
        expect(await screen.findByRole('link', { name: /SQL Workshop/ })).toBeInTheDocument();
        expect(screen.queryByRole('navigation', { name: 'Основные разделы' })).not.toBeInTheDocument();
        expect(document.querySelector('.layout')?.className).toBe('layout');
    });

    it('hides the bottom navigation on lab subscreens, which have their own back row', async () => {
        setSession('student');
        stubViewport({ phone: true });
        server.use(http.get(`${API}/public/api/v1/laboratories/lab-1`, () => HttpResponse.json({
            ...lab, description: 'Условие', narrative: '', goal: '', environmentUrl: null, credentials: null, hasFlag: false,
            flagAlreadySubmitted: false, reportStatus: 0, allowReportUpload: true, canResubmitReport: false, deadlineAtUtc: null, hints: [], report: null,
        })));
        openApp('/labs/lab-1');
        expect(await screen.findByRole('button', { name: 'Назад: Лабораторные' })).toBeInTheDocument();
        expect(screen.queryByRole('navigation', { name: 'Основные разделы' })).not.toBeInTheDocument();
        expect(document.querySelector('.layout')).toHaveClass('layout--lab-subscreen');
    });
});
