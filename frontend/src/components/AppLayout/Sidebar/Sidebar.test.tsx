import { render, screen, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import userEvent from '@testing-library/user-event';
import { it, expect, vi, beforeEach } from 'vitest';
import { http, HttpResponse } from 'msw';
import { API, server } from '../../../test/mocks/server';
import { Sidebar } from './Sidebar';
import DesktopOnlyScreen from '../../../pages/DesktopOnly/DesktopOnlyScreen';
import { renderPage } from '../../../test/render';
import { setSession } from '../../../test/helpers/session';

const user = { name: 'Иван Петров' };

// Преподаватель и админ видят счётчик «ждут проверки» у пункта «Проверка»
let summaryCalls = 0;
beforeEach(() => {
    summaryCalls = 0;
    server.use(http.get(`${API}/public/api/v1/teacher/reports/summary`, () => {
        summaryCalls += 1;
        return HttpResponse.json({ pending: 6, pendingLong: 2, revision: 0, accepted: 0, total: 6, oldestPendingAtUtc: null, longWaitDays: 5 });
    }));
});

it.each(['teacher', 'admin'] as const)('shows %s how many works wait for review and highlights the queue on a report', async role => {
    renderPage(<Sidebar role={role} user={user} onLogout={vi.fn()} />, '/teacher/reports/:id', '/teacher/reports/r1');
    const item = screen.getByRole('button', { name: /Проверка/ });
    expect(await within(item).findByLabelText('ждут проверки: 6')).toHaveTextContent('6');
    expect(item).toHaveAttribute('aria-current', 'page');
});

it('does not ask students for the review queue', () => {
    renderPage(<Sidebar role="student" user={user} onLogout={vi.fn()} />);
    expect(screen.queryByRole('button', { name: /Проверка/ })).not.toBeInTheDocument();
    expect(summaryCalls).toBe(0);
});

it('marks desktop-only sections on touch devices and keeps mobile-ready ones plain', () => {
    renderPage(<Sidebar role="student" user={user} onLogout={vi.fn()} touchDevice />);
    // CB-23: путь студента по лабораторным открыт на телефоне
    expect(within(screen.getByRole('button', { name: /Лабораторные/ })).queryByText('ПК')).not.toBeInTheDocument();
    expect(within(screen.getByRole('button', { name: /Главная/ })).queryByText('ПК')).not.toBeInTheDocument();
    expect(within(screen.getByRole('button', { name: /^Профиль/ })).queryByText('ПК')).not.toBeInTheDocument();
    expect(within(screen.getByRole('button', { name: /Вопросы/ })).queryByText('ПК')).not.toBeInTheDocument();
    expect(within(screen.getByRole('button', { name: /Календарь/ })).queryByText('ПК')).not.toBeInTheDocument();
    expect(within(screen.getByRole('button', { name: /Ведомость/ })).queryByText('ПК')).not.toBeInTheDocument();
    expect(within(screen.getByRole('button', { name: /прогресс/i })).queryByText('ПК')).not.toBeInTheDocument();
    expect(within(screen.getByRole('button', { name: /Форум/ })).queryByText('ПК')).not.toBeInTheDocument();
});

it('keeps teacher labs desktop-only on touch devices', () => {
    renderPage(<Sidebar role="teacher" user={user} onLogout={vi.fn()} touchDevice />);
    expect(within(screen.getByRole('button', { name: /Лабораторные/ })).getByText('ПК')).toBeInTheDocument();
});

it.each(['student', 'teacher', 'admin'] as const)('offers the forum to %s', role => {
    renderPage(<Sidebar role={role} user={user} onLogout={vi.fn()} />);
    expect(screen.getByRole('button', { name: /Форум/ })).toBeInTheDocument();
});

it('shows no badges on desktop', () => {
    renderPage(<Sidebar role="student" user={user} onLogout={vi.fn()} />);
    expect(screen.queryByText('ПК')).not.toBeInTheDocument();
});

it('closes the mobile menu after navigation', async () => {
    const onClose = vi.fn();
    renderPage(<Sidebar role="student" user={user} onLogout={vi.fn()} open onClose={onClose} touchDevice />);
    await userEvent.setup().click(screen.getByRole('button', { name: /^Профиль/ }));
    expect(onClose).toHaveBeenCalled();
    expect(screen.getByLabelText('Current route')).toHaveTextContent('/profile');
});

it('offers a way back to the dashboard from the desktop-only stub', async () => {
    setSession('student');
    renderPage(<DesktopOnlyScreen />);
    await userEvent.setup().click(screen.getByRole('button', { name: 'Вернуться на главную' }));
    expect(screen.getByLabelText('Current route')).toHaveTextContent('/dashboard');
});

it('goes back from the desktop-only stub when the user came from another screen, and explains what works on the phone', async () => {
    setSession('student');
    render(<MemoryRouter initialEntries={['/dashboard', '/users']} initialIndex={1}><Routes>
        <Route path="/users" element={<DesktopOnlyScreen />} />
        <Route path="/dashboard" element={<p>Главная открыта</p>} />
    </Routes></MemoryRouter>);
    expect(screen.getByText(/С телефона доступны главная, вопросы, форум/)).toBeInTheDocument();
    await userEvent.setup().click(screen.getByRole('button', { name: 'Назад' }));
    expect(screen.getByText('Главная открыта')).toBeInTheDocument();
});

it('offers no back button on a direct link to the desktop-only stub', () => {
    setSession('student');
    renderPage(<DesktopOnlyScreen />);
    expect(screen.queryByRole('button', { name: 'Назад' })).not.toBeInTheDocument();
});

it('hides the back button without a session', () => {
    renderPage(<DesktopOnlyScreen />);
    expect(screen.queryByRole('button', { name: 'Вернуться на главную' })).not.toBeInTheDocument();
});

it('offers analytics to teachers and admins, also on touch devices', () => {
    const { unmount } = renderPage(<Sidebar role="teacher" user={user} onLogout={vi.fn()} touchDevice />);
    expect(within(screen.getByRole('button', { name: /Аналитика/ })).queryByText('ПК')).not.toBeInTheDocument();
    unmount();
    renderPage(<Sidebar role="admin" user={user} onLogout={vi.fn()} />);
    expect(screen.getByRole('button', { name: /Аналитика/ })).toBeInTheDocument();
});
