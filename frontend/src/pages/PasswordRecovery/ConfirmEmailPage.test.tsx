import { describe, expect, it } from 'vitest';
import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import ConfirmEmailPage from './ConfirmEmailPage';
import { renderPage } from '../../test/render';
import { API, server } from '../../test/mocks/server';
import { setSession } from '../../test/helpers/session';

const TOKEN = 'AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_abcd';
const CONFIRM = `${API}/public/auth/email/confirm`;
const RESEND = `${API}/public/auth/email/confirmation/resend`;

describe('ConfirmEmailPage', () => {
    it('confirms the address once and offers to sign in', async () => {
        const bodies: unknown[] = [];
        server.use(http.post(CONFIRM, async ({ request }) => {
            bodies.push(await request.json());
            return new HttpResponse(null, { status: 204 });
        }));
        renderPage(<ConfirmEmailPage />, '/confirm-email', `/confirm-email#token=${TOKEN}`);

        expect(screen.getByRole('status', { name: 'Подтверждаем адрес…' })).toBeInTheDocument();
        const heading = await screen.findByRole('heading', { name: 'Адрес подтверждён' });
        await waitFor(() => expect(heading).toHaveFocus());
        expect(bodies).toEqual([{ token: TOKEN }]);
        expect(screen.getByRole('link', { name: 'Войти' })).toHaveAttribute('href', '/login');
    });

    it('sends a new letter for an expired link when signed in', async () => {
        setSession();
        let resent = 0;
        server.use(
            http.post(CONFIRM, () => HttpResponse.json({ code: 'auth.link_expired', message: 'Срок действия ссылки истёк' }, { status: 400 })),
            http.post(RESEND, () => { resent++; return new HttpResponse(null, { status: 202 }); }),
        );
        renderPage(<ConfirmEmailPage />, '/confirm-email', `/confirm-email#token=${TOKEN}`);

        expect(await screen.findByRole('heading', { name: 'Ссылка устарела' })).toBeInTheDocument();
        await userEvent.setup().click(screen.getByRole('button', { name: 'Отправить письмо ещё раз' }));
        expect(await screen.findByText('Письмо отправлено. Проверьте почту — ссылка действует 48 часов.')).toBeInTheDocument();
        expect(resent).toBe(1);
    });

    it('asks to sign in before resending when there is no session', async () => {
        server.use(http.post(CONFIRM, () => HttpResponse.json({ code: 'auth.link_used', message: 'Ссылка уже использована' }, { status: 400 })));
        renderPage(<ConfirmEmailPage />, '/confirm-email', `/confirm-email#token=${TOKEN}`);

        expect(await screen.findByRole('heading', { name: 'Ссылка уже использована' })).toBeInTheDocument();
        expect(screen.getByRole('link', { name: 'Войти' })).toHaveAttribute('href', '/login?next=%2Fconfirm-email');
        expect(screen.queryByRole('button', { name: 'Отправить письмо ещё раз' })).not.toBeInTheDocument();
    });

    it('reports an already confirmed address and a resend limit', async () => {
        setSession();
        let calls = 0;
        server.use(http.post(RESEND, () => {
            calls++;
            return calls === 1
                ? HttpResponse.json({ code: 'auth.rate_limited', message: 'Слишком много запросов', retryAfterSeconds: 90 }, { status: 429 })
                : HttpResponse.json({ code: 'auth.email_already_confirmed', message: 'Адрес уже подтверждён' }, { status: 409 });
        }));
        renderPage(<ConfirmEmailPage />, '/confirm-email');
        const user = userEvent.setup();

        expect(screen.getByRole('heading', { name: 'Подтвердите адрес' })).toBeInTheDocument();
        await user.click(screen.getByRole('button', { name: 'Отправить письмо ещё раз' }));
        expect(await screen.findByRole('alert')).toHaveTextContent('Слишком много запросов. Повторите через 2 минуты');
        await user.click(screen.getByRole('button', { name: 'Отправить письмо ещё раз' }));
        expect(await screen.findByText('Адрес уже подтверждён — ничего делать не нужно.')).toBeInTheDocument();
        expect(screen.getByRole('link', { name: 'На главную' })).toHaveAttribute('href', '/dashboard');
    });

    it('retries after a server failure', async () => {
        let calls = 0;
        server.use(http.post(CONFIRM, () => {
            calls++;
            return calls === 1
                ? HttpResponse.json({ code: 'server.internal_error', message: 'Внутренняя ошибка сервера', traceId: 'trace-1' }, { status: 500 })
                : new HttpResponse(null, { status: 204 });
        }));
        renderPage(<ConfirmEmailPage />, '/confirm-email', `/confirm-email#token=${TOKEN}`);

        expect(await screen.findByText('Не удалось подтвердить адрес. Повторите попытку', { selector: '.error-banner__message' })).toBeInTheDocument();
        await userEvent.setup().click(screen.getByRole('button', { name: 'Повторить' }));
        expect(await screen.findByRole('heading', { name: 'Адрес подтверждён' })).toBeInTheDocument();
        expect(calls).toBe(2);
    });
});
