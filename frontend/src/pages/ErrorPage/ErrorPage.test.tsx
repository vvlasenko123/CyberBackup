import { describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes, useNavigate } from 'react-router-dom';
import NotFound from '../NotFound';
import Unauthorized from '../Unauthorized';
import ProtectedRoute from '../../components/ProtectedRoute';
import App from '../../App';
import { renderPage } from '../../test/render';
import { setSession } from '../../test/helpers/session';
import { isMobileReady } from '../../utils/mobileReady';

describe('error pages by mockups p-116/p-117', () => {
    it('404 names the problem, focuses the heading and leads home', async () => {
        renderPage(<NotFound />, '/missing');
        const heading = screen.getByRole('heading', { level: 1, name: /^Ошибка 404\.\s*Эта страница не существует\.$/ });
        expect(heading).toHaveFocus();
        expect(screen.getByRole('main')).toBeInTheDocument();
        expect(document.title).toBe('Эта страница не существует. · NeoLab');
        await userEvent.setup().click(screen.getByRole('link', { name: 'Вернуться на главную' }));
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/dashboard');
    });

    it('401 explains the missing rights and offers home or another account', async () => {
        renderPage(<Unauthorized />, '/unauthorized');
        expect(screen.getByRole('heading', { level: 1, name: /^Ошибка 401\.\s*Доступ запрещён\.$/ })).toBeInTheDocument();
        expect(screen.getByText('У вас нет прав для просмотра этой страницы.')).toBeInTheDocument();
        expect(screen.getByRole('link', { name: 'Вернуться на главную' })).toHaveAttribute('href', '/dashboard');
        await userEvent.setup().click(screen.getByRole('link', { name: 'Войти под другой учётной записью' }));
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/logout');
    });

    it('a forbidden section shows the 401 page and Back skips the forbidden address', async () => {
        setSession('student');
        function BackButton() {
            const navigate = useNavigate();
            return <button onClick={() => navigate(-1)}>Назад</button>;
        }
        render(
            <MemoryRouter initialEntries={['/dashboard', '/users']} initialIndex={1}>
                <Routes>
                    <Route path="/dashboard" element={<p>Главная</p>} />
                    <Route path="/users" element={<ProtectedRoute allowedRoles={['admin']}><p>Пользователи</p></ProtectedRoute>} />
                    <Route path="/unauthorized" element={<><Unauthorized /><BackButton /></>} />
                </Routes>
            </MemoryRouter>,
        );
        expect(screen.getByRole('heading', { level: 1, name: /Доступ запрещён/ })).toBeInTheDocument();
        expect(screen.queryByText('Пользователи')).not.toBeInTheDocument();
        await userEvent.setup().click(screen.getByRole('button', { name: 'Назад' }));
        expect(screen.getByText('Главная')).toBeInTheDocument();
    });

    it('an unknown address shows 404 in the application router', async () => {
        window.history.replaceState({}, '', '/no-such-page');
        render(<App />);
        expect(await screen.findByRole('heading', { level: 1, name: /Эта страница не существует/ })).toBeInTheDocument();
    });

    it('an unknown address shows 404 on a phone instead of the desktop-only screen', async () => {
        vi.stubGlobal('matchMedia', (query: string) => ({
            matches: query === '(pointer: coarse)', media: query,
            addEventListener: () => {}, removeEventListener: () => {},
        }));
        window.history.replaceState({}, '', '/no-such-page');
        render(<App />);
        expect(await screen.findByRole('heading', { level: 1, name: /Эта страница не существует/ })).toBeInTheDocument();
    });

    it('keeps desktop-only sections gated on phones but lets error pages through', () => {
        expect(isMobileReady('/no-such-page')).toBe(true);
        expect(isMobileReady('/labs/abc/edit/extra')).toBe(true);
        expect(isMobileReady('/unauthorized')).toBe(true);
        expect(isMobileReady('/users')).toBe(false);
        expect(isMobileReady('/groups/g1')).toBe(false);
    });
});
