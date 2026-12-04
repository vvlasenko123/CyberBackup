import { describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { API, server } from '../test/mocks/server';
import { tokenFor } from '../test/helpers/session';
import ProtectedRoute from './ProtectedRoute';
import { renderPage } from '../test/render';
import { setSession } from '../test/helpers/session';

function renderProtected(roles = ['student'], path = '/private') {
    renderPage(<ProtectedRoute allowedRoles={roles}><h1>Private content</h1></ProtectedRoute>, path);
}

describe('ProtectedRoute', () => {
    it.each(['token'])('redirects when %s is missing', key => {
        setSession();
        localStorage.removeItem(key);
        renderProtected();
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/login');
        expect(screen.queryByText('Private content')).not.toBeInTheDocument();
    });
    it('clears an expired session and redirects when refresh is rejected', async () => {
        server.use(http.post(`${API}/public/auth/refresh`, () => new HttpResponse(null, { status: 401 })));
        setSession();
        localStorage.setItem('expiresAt', '2000-01-01T00:00:00Z');
        renderProtected();
        await waitFor(() => expect(screen.getByLabelText('Current route')).toHaveTextContent('/login'));
        for (const key of ['token', 'expiresAt', 'user_role', 'user_name']) {
            expect(localStorage.getItem(key)).toBeNull();
        }
    });
    it.each(['teacher', 'admin', null])('rejects an unauthorized role: %s', role => {
        setSession();
        if (role) localStorage.setItem('user_role', role);
        else localStorage.removeItem('user_role');
        renderProtected();
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/unauthorized');
    });
    it.each(['student', 'teacher', 'admin'])('allows the permitted role: %s', role => {
        setSession(role);
        renderProtected([role]);
        expect(screen.getByRole('heading', { name: 'Private content' })).toBeInTheDocument();
    });
    it('requires a password change', () => {
        setSession('student', true);
        renderProtected();
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/change-password');
    });
    it('allows access to the password change route', () => {
        setSession('student', true);
        renderProtected(['student'], '/change-password');
        expect(screen.getByRole('heading')).toHaveTextContent('Private content');
    });
});

it.each(['not-a-date', '2026-01-01T12:00:00.000Z'])('rejects invalid or exactly expired expiry when refresh is rejected: %s', async expiresAt => {
    server.use(http.post(`${API}/public/auth/refresh`, () => new HttpResponse(null, { status: 401 })));
    vi.spyOn(Date, 'now').mockReturnValue(Date.parse('2026-01-01T12:00:00.000Z'));
    setSession(); localStorage.setItem('expiresAt', expiresAt);
    renderProtected();
    await waitFor(() => expect(screen.getByLabelText('Current route')).toHaveTextContent('/login'));
    expect(localStorage.getItem('token')).toBeNull();
});
it('allows the last millisecond before expiration', () => {
    vi.spyOn(Date, 'now').mockReturnValue(Date.parse('2026-01-01T12:00:00.000Z') - 1);
    setSession(); localStorage.setItem('expiresAt', '2026-01-01T12:00:00.000Z');
    renderProtected(); expect(screen.getByText('Private content')).toBeInTheDocument();
});


it('restores an expired session before displaying the protected page', async () => {
    setSession(); localStorage.setItem('expiresAt', '2000-01-01');
    server.use(http.post(`${API}/public/auth/refresh`, () => HttpResponse.json({
        accessToken: tokenFor(), expiresAt: '2099-01-01',
    })));
    renderProtected();
    expect(await screen.findByText('Private content')).toBeInTheDocument();
    expect(screen.queryByLabelText('Current route')).not.toBeInTheDocument();
});

it('keeps the session and lets the user retry after a refresh network failure', async () => {
    setSession(); localStorage.setItem('expiresAt', '2000-01-01');
    server.use(http.post(`${API}/public/auth/refresh`, () => HttpResponse.error()));
    renderProtected();
    expect(await screen.findByRole('alert')).toHaveTextContent('Проверьте соединение');
    expect(localStorage.getItem('token')).toBe(tokenFor());
    server.use(http.post(`${API}/public/auth/refresh`, () => HttpResponse.json({
        accessToken: tokenFor(), expiresAt: '2099-01-01',
    })));
    await userEvent.setup().click(screen.getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByText('Private content')).toBeInTheDocument();
});

function LoginDestination() {
    const location = useLocation();
    return <output aria-label="Login address">{location.pathname + location.search}</output>;
}

function renderAt(entry: string) {
    render(<MemoryRouter initialEntries={[entry]}>
        <Routes>
            <Route path="/labs/:labId" element={<ProtectedRoute allowedRoles={['student']}><h1>Private content</h1></ProtectedRoute>} />
            <Route path="/login" element={<LoginDestination />} />
        </Routes>
    </MemoryRouter>);
}

it('sends a rejected session to login with the original screen and an expiry reason', async () => {
    server.use(http.post(`${API}/public/auth/refresh`, () => HttpResponse.json(
        { code: 'auth.session_expired', message: 'Сессия истекла. Войдите снова' }, { status: 401 })));
    setSession(); localStorage.setItem('expiresAt', '2000-01-01');
    renderAt('/labs/7?tab=report');
    expect(await screen.findByLabelText('Login address'))
        .toHaveTextContent('/login?next=%2Flabs%2F7%3Ftab%3Dreport&reason=session_expired');
    expect(localStorage.getItem('token')).toBeNull();
});

it('keeps the original screen but no expiry message when there was no session', () => {
    renderAt('/labs/7');
    expect(screen.getByLabelText('Login address')).toHaveTextContent('/login?next=%2Flabs%2F7');
    expect(screen.getByLabelText('Login address')).not.toHaveTextContent('reason');
});
