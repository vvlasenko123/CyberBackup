import { describe, expect, it } from 'vitest';
import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import ResetPasswordPage from './ResetPasswordPage';
import { renderPage } from '../../test/render';
import { API, server } from '../../test/mocks/server';
import { setSession } from '../../test/helpers/session';

const TOKEN = 'AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_abcd';
const VALIDATE = `${API}/public/auth/password/reset/validate`;
const RESET = `${API}/public/auth/password/reset`;
const EXPIRES = '2026-12-01T09:30:00Z';

function validLink(onToken?: (token: string | null) => void) {
    return http.get(VALIDATE, ({ request }) => {
        onToken?.(new URL(request.url).searchParams.get('token'));
        return HttpResponse.json({ status: 'valid', expiresAt: EXPIRES });
    });
}

const linkError = (code: string, message = 'Ссылка') => HttpResponse.json({ code, message, traceId: 't' }, { status: 400 });

async function openForm() {
    renderPage(<ResetPasswordPage />, '/reset-password', `/reset-password#token=${TOKEN}`);
    return screen.findByRole('heading', { name: 'Новый пароль' });
}

async function fill(password: string, repeat = password) {
    const user = userEvent.setup();
    await user.type(screen.getByLabelText('Новый пароль'), password);
    await user.type(screen.getByLabelText('Повторите пароль'), repeat);
    return user;
}

describe('ResetPasswordPage', () => {
    it('explains a missing link without calling the API', () => {
        renderPage(<ResetPasswordPage />, '/reset-password');
        expect(screen.getByRole('heading', { name: 'Ссылка недействительна' })).toBeInTheDocument();
        expect(screen.getByRole('link', { name: 'Запросить новую ссылку' })).toHaveAttribute('href', '/forgot-password');
    });

    it('checks the link behind a skeleton, then shows the form with policy hints', async () => {
        let seen: string | null = null;
        server.use(validLink(token => { seen = token; }));
        renderPage(<ResetPasswordPage />, '/reset-password', `/reset-password#token=${TOKEN}`);

        expect(screen.getByRole('status', { name: 'Проверяем ссылку…' })).toBeInTheDocument();
        expect(await screen.findByRole('heading', { name: 'Новый пароль' })).toBeInTheDocument();
        expect(seen).toBe(TOKEN);
        expect(screen.getByText('Не менее 8 символов')).toBeInTheDocument();
        expect(screen.getByText(/^Ссылка действует до \d{2}:\d{2}\.$/)).toBeInTheDocument();
        expect(screen.getByLabelText('Новый пароль')).toHaveAttribute('autocomplete', 'new-password');
        expect(screen.getByLabelText('Повторите пароль')).toHaveAttribute('autocomplete', 'new-password');
    });

    it('shows and hides the password', async () => {
        server.use(validLink());
        await openForm();
        const user = userEvent.setup();
        const field = screen.getByLabelText('Новый пароль');
        const [toggle] = screen.getAllByRole('button', { name: 'Показать пароль' });

        await user.click(toggle);
        expect(field).toHaveAttribute('type', 'text');
        expect(toggle).toHaveAttribute('aria-pressed', 'true');
        await user.click(screen.getByRole('button', { name: 'Скрыть пароль' }));
        expect(field).toHaveAttribute('type', 'password');
    });

    it('validates length and match before sending', async () => {
        let calls = 0;
        server.use(validLink(), http.post(RESET, () => { calls++; return new HttpResponse(null, { status: 204 }); }));
        await openForm();
        const user = await fill('short', 'other');
        await user.click(screen.getByRole('button', { name: 'Сохранить пароль' }));

        expect(screen.getByText('Пароль короче 8 символов')).toBeInTheDocument();
        expect(screen.getByText('Пароли не совпадают')).toBeInTheDocument();
        expect(screen.getByLabelText('Новый пароль')).toHaveAttribute('aria-invalid', 'true');
        expect(calls).toBe(0);
    });

    it('saves the new password once, signs out locally and offers to sign in', async () => {
        setSession();
        let release!: () => void;
        const pending = new Promise<void>(resolve => { release = resolve; });
        const bodies: unknown[] = [];
        server.use(validLink(), http.post(RESET, async ({ request }) => {
            bodies.push(await request.json());
            await pending;
            return new HttpResponse(null, { status: 204 });
        }));
        await openForm();
        const user = await fill('LabPortal#27');
        await user.click(screen.getByRole('button', { name: 'Сохранить пароль' }));
        const saving = screen.getByRole('button', { name: 'Сохраняем…' });
        expect(saving).toBeDisabled();
        await user.click(saving);
        release();

        const heading = await screen.findByRole('heading', { name: 'Пароль изменён' });
        await waitFor(() => expect(heading).toHaveFocus());
        expect(bodies).toEqual([{ token: TOKEN, newPassword: 'LabPortal#27' }]);
        expect(localStorage.getItem('token')).toBeNull();
        await user.click(screen.getByRole('link', { name: 'Войти' }));
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/login');
    });

    it.each([
        ['auth.link_expired', 'Ссылка устарела'],
        ['auth.link_used', 'Ссылка уже использована'],
        ['auth.link_invalid', 'Ссылка недействительна'],
    ])('shows %s from the link check', async (code, title) => {
        server.use(http.get(VALIDATE, () => linkError(code)));
        renderPage(<ResetPasswordPage />, '/reset-password', `/reset-password#token=${TOKEN}`);

        const heading = await screen.findByRole('heading', { name: title });
        await waitFor(() => expect(heading).toHaveFocus());
        await userEvent.setup().click(screen.getByRole('link', { name: 'Запросить новую ссылку' }));
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/forgot-password');
    });

    it('switches to «Ссылка уже использована» when the link is used meanwhile', async () => {
        server.use(validLink(), http.post(RESET, () => linkError('auth.link_used')));
        await openForm();
        const user = await fill('LabPortal#27');
        await user.click(screen.getByRole('button', { name: 'Сохранить пароль' }));

        expect(await screen.findByRole('heading', { name: 'Ссылка уже использована' })).toBeInTheDocument();
    });

    it('shows the server password rule at the field', async () => {
        server.use(validLink(), http.post(RESET, () => HttpResponse.json({
            code: 'password.invalid', message: 'Пароль должен содержать от 8 до 128 символов',
        }, { status: 400 })));
        await openForm();
        const user = await fill('        x');
        await user.click(screen.getByRole('button', { name: 'Сохранить пароль' }));

        expect(await screen.findByText('Пароль должен содержать от 8 до 128 символов')).toBeInTheDocument();
        expect(screen.getByLabelText('Новый пароль')).toHaveValue('        x');
    });

    it('keeps the form after a rate limit or server failure', async () => {
        let calls = 0;
        server.use(validLink(), http.post(RESET, () => {
            calls++;
            return calls === 1
                ? HttpResponse.json({ code: 'server.internal_error', message: 'Внутренняя ошибка сервера', traceId: 'trace-500' }, { status: 500 })
                : new HttpResponse(null, { status: 204 });
        }));
        await openForm();
        const user = await fill('LabPortal#27');
        await user.click(screen.getByRole('button', { name: 'Сохранить пароль' }));

        expect(await screen.findByText('Не удалось сохранить пароль. Повторите попытку')).toBeInTheDocument();
        expect(screen.getByText('trace-500')).toBeInTheDocument();
        expect(screen.getByLabelText('Новый пароль')).toHaveValue('LabPortal#27');
        await user.click(screen.getByRole('button', { name: 'Повторить' }));
        expect(await screen.findByRole('heading', { name: 'Пароль изменён' })).toBeInTheDocument();
    });

    it('retries a failed link check', async () => {
        let calls = 0;
        server.use(http.get(VALIDATE, () => {
            calls++;
            return calls === 1 ? HttpResponse.error() : HttpResponse.json({ status: 'valid', expiresAt: EXPIRES });
        }));
        renderPage(<ResetPasswordPage />, '/reset-password', `/reset-password?token=${TOKEN}`);

        expect(await screen.findByText('Нет связи с сервером. Проверьте интернет и повторите')).toBeInTheDocument();
        await userEvent.setup().click(screen.getByRole('button', { name: 'Повторить' }));
        expect(await screen.findByRole('heading', { name: 'Новый пароль' })).toBeInTheDocument();
        await waitFor(() => expect(calls).toBe(2));
    });
});
