import { describe, expect, it } from 'vitest';
import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import ForgotPasswordPage from './ForgotPasswordPage';
import { renderPage } from '../../test/render';
import { API, server } from '../../test/mocks/server';

const FORGOT = `${API}/public/auth/password/forgot`;
const ACCEPTED = { message: 'Если к адресу привязан аккаунт NeoLab, на него придёт письмо со ссылкой для смены пароля' };

const emailInput = () => screen.getByLabelText('Email');

describe('ForgotPasswordPage', () => {
    it('validates the address on the client without a request', async () => {
        let calls = 0;
        server.use(http.post(FORGOT, () => { calls++; return HttpResponse.json(ACCEPTED, { status: 202 }); }));
        renderPage(<ForgotPasswordPage />, '/forgot-password');
        const user = userEvent.setup();

        await user.click(screen.getByRole('button', { name: 'Отправить ссылку' }));
        expect(screen.getByText('Введите почту')).toBeInTheDocument();
        expect(emailInput()).toHaveAttribute('aria-invalid', 'true');

        await user.type(emailInput(), 'student@');
        await user.click(screen.getByRole('button', { name: 'Отправить ссылку' }));
        expect(screen.getByText('Проверьте адрес: например, student@urfu.ru')).toBeInTheDocument();
        expect(calls).toBe(0);
        expect(emailInput()).toHaveAttribute('autocomplete', 'email');
    });

    it('sends the link once, shows «Проверьте почту» and lets the user change the address', async () => {
        let release!: () => void;
        const pending = new Promise<void>(resolve => { release = resolve; });
        const bodies: unknown[] = [];
        server.use(http.post(FORGOT, async ({ request }) => {
            bodies.push(await request.json());
            await pending;
            return HttpResponse.json(ACCEPTED, { status: 202 });
        }));
        renderPage(<ForgotPasswordPage />, '/forgot-password');
        const user = userEvent.setup();
        await user.type(emailInput(), '  student@urfu.ru ');
        await user.keyboard('{Enter}');

        const sending = screen.getByRole('button', { name: 'Отправляем…' });
        expect(sending).toBeDisabled();
        await user.click(sending);
        release();

        const heading = await screen.findByRole('heading', { name: 'Проверьте почту' });
        await waitFor(() => expect(heading).toHaveFocus());
        expect(screen.getByText(/Если к адресу student@urfu\.ru привязан аккаунт NeoLab/)).toBeInTheDocument();
        expect(bodies).toEqual([{ email: 'student@urfu.ru' }]);

        await user.click(screen.getByRole('button', { name: 'Изменить адрес' }));
        expect(emailInput()).toHaveValue('student@urfu.ru');
        expect(emailInput()).toHaveFocus();
    });

    it('explains the rate limit with the wait time and no retry button', async () => {
        server.use(http.post(FORGOT, () => HttpResponse.json({
            code: 'auth.rate_limited', message: 'Слишком много запросов. Повторите через 40 мин', retryAfterSeconds: 2400,
            traceId: 'trace-429',
        }, { status: 429, headers: { 'Retry-After': '2400' } })));
        renderPage(<ForgotPasswordPage />, '/forgot-password');
        const user = userEvent.setup();
        await user.type(emailInput(), 'student@urfu.ru');
        await user.click(screen.getByRole('button', { name: 'Отправить ссылку' }));

        expect(await screen.findByRole('alert')).toHaveTextContent('Слишком много запросов. Повторите через 40 минут');
        expect(screen.queryByRole('button', { name: 'Повторить' })).not.toBeInTheDocument();
        expect(emailInput()).toHaveValue('student@urfu.ru');
    });

    it('keeps the input after a network failure and retries', async () => {
        let calls = 0;
        server.use(http.post(FORGOT, () => {
            calls++;
            return calls === 1 ? HttpResponse.error() : HttpResponse.json(ACCEPTED, { status: 202 });
        }));
        renderPage(<ForgotPasswordPage />, '/forgot-password');
        const user = userEvent.setup();
        await user.type(emailInput(), 'student@urfu.ru');
        await user.click(screen.getByRole('button', { name: 'Отправить ссылку' }));

        expect(await screen.findByText('Нет связи с сервером. Проверьте интернет и повторите')).toBeInTheDocument();
        expect(emailInput()).toHaveValue('student@urfu.ru');
        await user.click(screen.getByRole('button', { name: 'Повторить' }));
        expect(await screen.findByRole('heading', { name: 'Проверьте почту' })).toBeInTheDocument();
        expect(calls).toBe(2);
    });

    it('shows a server field error at the field', async () => {
        server.use(http.post(FORGOT, () => HttpResponse.json({
            code: 'request.invalid', message: 'Проверьте данные запроса', errors: { email: ['The Email field is not a valid e-mail address.'] },
        }, { status: 400 })));
        renderPage(<ForgotPasswordPage />, '/forgot-password');
        const user = userEvent.setup();
        await user.type(emailInput(), 'student@urfu.ru');
        await user.click(screen.getByRole('button', { name: 'Отправить ссылку' }));

        expect(await screen.findByText('Проверьте адрес: например, student@urfu.ru')).toBeInTheDocument();
        expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    });

    it('goes back to the login page', async () => {
        renderPage(<ForgotPasswordPage />, '/forgot-password');
        await userEvent.setup().click(screen.getByRole('link', { name: 'Вернуться ко входу' }));
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/login');
    });
});
