import { expect, test } from '@playwright/test';
import { leaderboard, progress } from '../src/test/fixtures';
import { mockApi, shell, tokenFor } from './support/api';

const dashboard = {
    ...shell,
    'GET /public/api/v1/user/get/user-1': () => ({ json: { id: 'user-1', fullName: 'Иван Петров' } }),
    'GET /public/api/v1/laboratories/progress/my': () => ({ json: progress }),
    'GET /public/api/v1/laboratories/progress/leaderboard': () => ({ json: leaderboard }),
    'GET /public/api/v1/posts': () => ({ json: { items: [], totalCount: 0, page: 1, pageSize: 20 } }),
};

test('student signs in and lands on the dashboard', async ({ page }) => {
    let credentials: unknown;
    const api = await mockApi(page, {
        ...dashboard,
        'POST /public/auth/login': request => {
            credentials = request.postDataJSON();
            return { json: { accessToken: tokenFor('student'), expiresAt: '2099-01-01T00:00:00Z', mustChangePassword: false } };
        },
    });

    await page.goto('/login');
    await page.getByPlaceholder('student@urfu.ru').fill('ivan@example.com');
    await page.getByPlaceholder('••••••••').fill('Secret-password-1');
    await page.getByRole('button', { name: 'Войти' }).click();

    await expect(page).toHaveURL(/\/dashboard$/);
    await expect(page.getByText('Иван Петров').first()).toBeVisible();
    expect(credentials).toEqual({ email: 'ivan@example.com', password: 'Secret-password-1' });
    expect(await page.evaluate(() => localStorage.getItem('user_role'))).toBe('student');
    expect(api.unexpected).toEqual([]);
});

test('wrong password keeps the user on the sign-in form with the reason', async ({ page }) => {
    const api = await mockApi(page, {
        'POST /public/auth/login': () => ({
            status: 401,
            json: { code: 'auth.invalid_credentials', message: 'Неверная почта или пароль', traceId: 'e2e' },
        }),
    });

    await page.goto('/login');
    await page.getByPlaceholder('student@urfu.ru').fill('ivan@example.com');
    await page.getByPlaceholder('••••••••').fill('wrong');
    await page.getByRole('button', { name: 'Войти' }).click();

    await expect(page.getByText('Неверная почта или пароль')).toBeVisible();
    await expect(page).toHaveURL(/\/login$/);
    await expect(page.getByRole('button', { name: 'Войти' })).toBeEnabled();
    expect(await page.evaluate(() => localStorage.getItem('token'))).toBeNull();
    expect(api.unexpected).toEqual([]);
});
