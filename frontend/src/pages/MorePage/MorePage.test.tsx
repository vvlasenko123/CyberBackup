import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it, vi } from 'vitest';
import MorePage from './MorePage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { setSession } from '../../test/helpers/session';

describe('MorePage (CB-23, макет 127)', () => {
    it('lists the student sections that are not in the bottom bar', async () => {
        setSession('student');
        localStorage.setItem('user_name', 'Куст Глеб');
        renderPage(<MorePage />, '/more');
        expect(screen.getByRole('link', { name: 'Открыть профиль: Куст Глеб' })).toHaveAttribute('href', '/profile');
        const sections = screen.getByRole('navigation', { name: 'Разделы' });
        expect(within(sections).getAllByRole('link').map(link => [link.textContent, link.getAttribute('href')])).toEqual([
            ['Мой прогресс', '/progress'], ['Ведомость', '/statement'], ['Вопросы', '/questions'], ['Календарь', '/calendar'], ['Форум', '/forum'],
        ]);
        await userEvent.setup().click(within(sections).getByRole('link', { name: 'Ведомость' }));
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/statement');
    });

    it('asks before signing out and signs out on confirmation', async () => {
        setSession('student');
        let loggedOut = false;
        server.use(http.post(`${API}/public/auth/logout`, () => {
            loggedOut = true;
            return new HttpResponse(null, { status: 204 });
        }));
        renderPage(<MorePage />, '/more');
        const user = userEvent.setup();
        await user.click(screen.getByRole('button', { name: 'Выйти из аккаунта' }));
        const dialog = screen.getByRole('alertdialog', { name: 'Выйти из аккаунта?' });
        expect(within(dialog).getByRole('button', { name: 'Остаться' })).toHaveFocus();
        await user.click(within(dialog).getByRole('button', { name: 'Остаться' }));
        expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
        expect(loggedOut).toBe(false);

        await user.click(screen.getByRole('button', { name: 'Выйти из аккаунта' }));
        await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Выйти' }));
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/login');
        await vi.waitFor(() => expect(loggedOut).toBe(true));
    });
});
