import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { http, HttpResponse } from 'msw';
import ProfilePage from './ProfilePage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { setSession } from '../../test/helpers/session';
import { progress, leaderboard } from '../../test/fixtures';

const ME = `${API}/public/api/v1/user/me`;
const AVATAR = `${ME}/avatar`;

const me = (overrides: Record<string, unknown> = {}) => ({
    id: 'user-1',
    email: 'ivan@example.com',
    fullName: 'Иван Петров',
    role: 0,
    isActive: true,
    mustChangePassword: false,
    createdAt: '2026-10-01T10:00:00.1234567+00:00',
    updatedAt: '2026-10-01T10:00:00+00:00',
    avatarUpdatedAt: null,
    phone: null,
    telegram: null,
    vk: 'ivan.vk',
    about: null,
    ...overrides,
});

const mockStats = () => server.use(
    http.get(`${API}/public/api/v1/laboratories/progress/my`, () => HttpResponse.json(progress)),
    http.get(`${API}/public/api/v1/laboratories/progress/leaderboard`, () => HttpResponse.json(leaderboard)),
    http.get(`${API}/public/api/v1/gradebook/my`, () => HttpResponse.json({ student: { id: 'user-1', fullName: 'Иван Петров', groupName: 'РИ-330942' } })),
);

const mockMe = (body: ReturnType<typeof me> = me()) => server.use(http.get(ME, () => HttpResponse.json(body)));

/** PUT /user/me: запоминает тела и отвечает как сервер (нормализует телефон и Telegram). */
const mockSave = (respond?: (body: Record<string, string>) => Response | undefined) => {
    const bodies: Record<string, string>[] = [];
    server.use(http.put(ME, async ({ request }) => {
        const body = await request.json() as Record<string, string>;
        bodies.push(body);
        const custom = respond?.(body);
        if (custom) return custom;
        return HttpResponse.json(me({
            phone: body.phone ? body.phone.replace(/[^\d+]/g, '') : null,
            telegram: body.telegram ? body.telegram.replace(/^@/, '') : null,
            vk: body.vk || null,
            about: body.about || null,
        }));
    }));
    return bodies;
};

const openEditor = async (user: ReturnType<typeof userEvent.setup>) => {
    await user.click(await screen.findByRole('button', { name: /Редактировать/ }, { timeout: 2000 }));
    return screen.getByRole('dialog', { name: 'Редактирование профиля' });
};

const waitForProfile = async () => {
    await waitFor(() => expect(screen.getByRole('button', { name: /Редактировать/ })).toBeEnabled());
};

let createObjectURL: ReturnType<typeof vi.fn>;
let revokeObjectURL: ReturnType<typeof vi.fn>;

beforeEach(() => {
    let counter = 0;
    createObjectURL = vi.fn(() => `blob:avatar-${++counter}`);
    revokeObjectURL = vi.fn();
    Object.defineProperty(URL, 'createObjectURL', { configurable: true, writable: true, value: createObjectURL });
    Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, writable: true, value: revokeObjectURL });
});

afterEach(() => {
    Reflect.deleteProperty(URL, 'createObjectURL');
    Reflect.deleteProperty(URL, 'revokeObjectURL');
});

describe('загрузка профиля', () => {
    it('shows the student profile from /user/me and real progress without calling /user/get', async () => {
        setSession('student'); mockMe(); mockStats();
        renderPage(<ProfilePage />);

        expect(await screen.findByRole('heading', { name: 'Иван Петров' })).toBeInTheDocument();
        expect(await screen.findByText('ivan@example.com')).toHaveAttribute('href', 'mailto:ivan@example.com');
        expect(await screen.findByText('1/2')).toBeInTheDocument();
        expect(screen.getByText('#1')).toBeInTheDocument();
        expect(screen.getByText('Сети')).toBeInTheDocument();
        expect(screen.getByText('РИ-330942')).toBeInTheDocument();
        expect(screen.getByText(/На платформе с октября 2026/)).toBeInTheDocument();
        expect(screen.getAllByText('Не указан')).toHaveLength(2);
        expect(screen.getByRole('button', { name: /Расскажите о себе/ })).toBeInTheDocument();
    });

    it('shows skeletons while the profile is loading', async () => {
        setSession('teacher');
        server.use(http.get(ME, async () => { await new Promise(resolve => setTimeout(resolve, 50)); return HttpResponse.json(me()); }));
        renderPage(<ProfilePage />);

        expect(screen.getByRole('status', { name: 'Загрузка контактов' })).toBeInTheDocument();
        expect(screen.getByRole('button', { name: /Редактировать/ })).toBeDisabled();
        await waitForProfile();
        expect(screen.queryByRole('status', { name: 'Загрузка контактов' })).not.toBeInTheDocument();
    });

    it('shows saved contacts and about formatted for a teacher without student requests', async () => {
        setSession('teacher');
        mockMe(me({ role: 1, phone: '+79001234567', telegram: 'ivan_petrov', about: 'Веду курс по сетям' }));
        renderPage(<ProfilePage />);

        expect(await screen.findByText('Веду курс по сетям')).toBeInTheDocument();
        expect(screen.getByText('+7 (900) 123-45-67')).toHaveAttribute('href', 'tel:+79001234567');
        const telegram = screen.getByText('@ivan_petrov');
        expect(telegram).toHaveAttribute('href', 'https://t.me/ivan_petrov');
        expect(telegram).toHaveAttribute('rel', 'noopener noreferrer');
        expect(screen.queryByText('Статистика')).not.toBeInTheDocument();
    });

    it('shows an error with retry when the profile cannot be loaded', async () => {
        setSession('student'); mockStats();
        let calls = 0;
        server.use(http.get(ME, () => (++calls === 1 ? HttpResponse.json({ code: 'server.internal_error' }, { status: 500 }) : HttpResponse.json(me()))));
        const user = userEvent.setup();
        renderPage(<ProfilePage />);

        expect(await screen.findByRole('alert')).toHaveTextContent('Не удалось загрузить профиль');
        expect(screen.getByRole('heading', { name: 'Test User' })).toBeInTheDocument();
        expect(screen.getByRole('button', { name: /Редактировать/ })).toBeDisabled();

        await user.click(screen.getByRole('button', { name: 'Повторить' }));
        expect(await screen.findByRole('heading', { name: 'Иван Петров' })).toBeInTheDocument();
        expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    });
});

describe('редактирование', () => {
    it('validates fields, sends the full contact set with hidden VK and returns focus', async () => {
        setSession('teacher'); mockMe();
        const bodies = mockSave();
        const user = userEvent.setup();
        renderPage(<ProfilePage />);
        await waitForProfile();
        const dialog = await openEditor(user);
        const phone = within(dialog).getByLabelText('Телефон');
        expect(phone).toHaveFocus();

        await user.type(phone, '123');
        await user.type(within(dialog).getByLabelText('Telegram'), '@1abc');
        await user.click(within(dialog).getByRole('button', { name: 'Сохранить' }));
        expect(within(dialog).getByText(/от 10 до 15 цифр/)).toBeInTheDocument();
        expect(within(dialog).getByText(/первая — буква/)).toBeInTheDocument();
        expect(phone).toHaveAttribute('aria-invalid', 'true');
        expect(phone).toHaveFocus();
        expect(bodies).toHaveLength(0);

        await user.clear(phone);
        await user.type(phone, '+7 (900) 123-45-67');
        await user.clear(within(dialog).getByLabelText('Telegram'));
        await user.type(within(dialog).getByLabelText('Telegram'), '@ivan_petrov');
        await user.type(within(dialog).getByLabelText('О себе'), '  Люблю CTF  ');
        await user.click(within(dialog).getByRole('button', { name: 'Сохранить' }));

        expect(await screen.findByText('Профиль сохранён')).toBeInTheDocument();
        expect(bodies).toEqual([{ phone: '+7 (900) 123-45-67', telegram: '@ivan_petrov', vk: 'ivan.vk', about: 'Люблю CTF' }]);
        expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
        expect(screen.getByText('@ivan_petrov')).toBeInTheDocument();
        expect(screen.getByText('+7 (900) 123-45-67')).toBeInTheDocument();
        expect(screen.getByText('Люблю CTF')).toBeInTheDocument();
        expect(screen.getByRole('button', { name: /Редактировать/ })).toHaveFocus();
    });

    it('clears a contact by sending an empty value', async () => {
        setSession('teacher'); mockMe(me({ phone: '+79001234567', telegram: 'ivan_petrov' }));
        const bodies = mockSave();
        const user = userEvent.setup();
        renderPage(<ProfilePage />);
        await waitForProfile();
        const dialog = await openEditor(user);

        expect(within(dialog).getByLabelText('Телефон')).toHaveValue('+7 (900) 123-45-67');
        await user.clear(within(dialog).getByLabelText('Телефон'));
        await user.click(within(dialog).getByRole('button', { name: 'Сохранить' }));

        await screen.findByText('Профиль сохранён');
        expect(bodies[0]).toEqual({ phone: '', telegram: '@ivan_petrov', vk: 'ivan.vk', about: '' });
        expect(screen.getAllByText('Не указан')).toHaveLength(1);
    });

    it('keeps the entered data on a server error and saves on retry', async () => {
        setSession('teacher'); mockMe();
        let attempt = 0;
        const bodies = mockSave(() => (++attempt === 1 ? HttpResponse.json({ code: 'server.internal_error', message: 'x' }, { status: 500 }) : undefined));
        const user = userEvent.setup();
        renderPage(<ProfilePage />);
        await waitForProfile();
        const dialog = await openEditor(user);

        await user.type(within(dialog).getByLabelText('Телефон'), '+7 900 765 43 21');
        await user.type(within(dialog).getByLabelText('О себе'), 'Черновик');
        await user.click(within(dialog).getByRole('button', { name: 'Сохранить' }));

        expect(await within(dialog).findByRole('alert')).toHaveTextContent('Введённые данные не потеряны');
        expect(within(dialog).getByLabelText('Телефон')).toHaveValue('+7 900 765 43 21');
        expect(within(dialog).getByLabelText('О себе')).toHaveValue('Черновик');

        await user.click(within(dialog).getByRole('button', { name: 'Сохранить' }));
        expect(await screen.findByText('Профиль сохранён')).toBeInTheDocument();
        expect(bodies).toHaveLength(2);
        expect(bodies[1]).toEqual(bodies[0]);
    });

    it('shows a server validation error next to the field', async () => {
        setSession('teacher'); mockMe();
        mockSave(() => HttpResponse.json({ code: 'profile.telegram_invalid', message: 'Telegram' }, { status: 400 }));
        const user = userEvent.setup();
        renderPage(<ProfilePage />);
        await waitForProfile();
        const dialog = await openEditor(user);

        await user.type(within(dialog).getByLabelText('Telegram'), 'https://t.me/ivan_petrov');
        await user.click(within(dialog).getByRole('button', { name: 'Сохранить' }));

        const telegram = within(dialog).getByLabelText('Telegram');
        await waitFor(() => expect(telegram).toHaveAttribute('aria-invalid', 'true'));
        expect(telegram).toHaveAccessibleDescription(/первая — буква/);
        expect(telegram).toHaveFocus();
        expect(telegram).toHaveValue('https://t.me/ivan_petrov');
    });

    it('blocks saving when about is longer than 300 characters', async () => {
        setSession('teacher'); mockMe();
        const bodies = mockSave();
        const user = userEvent.setup();
        renderPage(<ProfilePage />);
        await waitForProfile();
        const dialog = await openEditor(user);
        const about = within(dialog).getByLabelText('О себе');

        await user.click(about);
        await user.paste('я'.repeat(301));
        expect(within(dialog).getByText('301 / 300')).toBeInTheDocument();
        await user.click(within(dialog).getByRole('button', { name: 'Сохранить' }));

        expect(within(dialog).getByText('Сократите текст до 300 символов')).toBeInTheDocument();
        expect(about).toHaveFocus();
        expect(bodies).toHaveLength(0);
    });

    it('traps focus, closes on Escape and returns focus to the edit button', async () => {
        setSession('teacher'); mockMe();
        const user = userEvent.setup();
        renderPage(<ProfilePage />);
        await waitForProfile();
        const dialog = await openEditor(user);

        const close = within(dialog).getByRole('button', { name: 'Закрыть' });
        const save = within(dialog).getByRole('button', { name: 'Сохранить' });
        close.focus();
        await user.tab({ shift: true });
        expect(save).toHaveFocus();
        await user.tab();
        expect(close).toHaveFocus();

        await user.keyboard('{Escape}');
        expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
        expect(screen.getByRole('button', { name: /Редактировать/ })).toHaveFocus();
    });
});

describe('перенос данных из profile_mock', () => {
    it('moves local data to the server once, keeps server values and removes the key', async () => {
        setSession('teacher');
        localStorage.setItem('profile_mock:user-1', JSON.stringify({
            phone: '+7 (900) 111-22-33', telegram: '@old_name', about: 'Старый текст', groupName: 'РИ-1', avatarUrl: null,
        }));
        mockMe(me({ telegram: 'server_tg' }));
        const bodies = mockSave();
        renderPage(<ProfilePage />);

        expect(await screen.findByText('Старый текст')).toBeInTheDocument();
        expect(bodies).toEqual([{ phone: '+7 (900) 111-22-33', telegram: '@server_tg', vk: 'ivan.vk', about: 'Старый текст' }]);
        expect(localStorage.getItem('profile_mock:user-1')).toBeNull();
        expect(screen.getByText('@server_tg')).toBeInTheDocument();
    });

    it('uploads the locally stored photo when the server has none', async () => {
        setSession('teacher');
        const png = btoa('\x89PNG\r\n\x1a\nfake');
        localStorage.setItem('profile_mock:user-1', JSON.stringify({ avatarUrl: `data:image/png;base64,${png}` }));
        mockMe();
        const uploads: { name: string; type: string }[] = [];
        server.use(http.put(AVATAR, async ({ request }) => {
            const file = (await request.formData()).get('file') as File;
            uploads.push({ name: file.name, type: file.type });
            return HttpResponse.json({ avatarUpdatedAt: '2026-11-30T10:00:00Z' });
        }));
        renderPage(<ProfilePage />);

        await waitFor(() => expect(screen.getByRole('img', { name: 'Фото: Иван Петров' })).toHaveAttribute('src', 'blob:avatar-1'));
        expect(uploads).toEqual([{ name: 'avatar.png', type: 'image/png' }]);
        expect(localStorage.getItem('profile_mock:user-1')).toBeNull();
    });

    it('keeps the key for the next visit when the server is unreachable', async () => {
        setSession('teacher');
        localStorage.setItem('profile_mock:user-1', JSON.stringify({ about: 'Не потерять' }));
        mockMe();
        server.use(http.put(ME, () => HttpResponse.error()));
        renderPage(<ProfilePage />);

        await waitForProfile();
        expect(screen.getByRole('button', { name: /Расскажите о себе/ })).toBeInTheDocument();
        expect(localStorage.getItem('profile_mock:user-1')).not.toBeNull();
    });

    it('drops invalid local values without a request and removes the key', async () => {
        setSession('teacher');
        localStorage.setItem('profile_mock:user-1', JSON.stringify({ telegram: '@1bad', phone: '12' }));
        mockMe();
        renderPage(<ProfilePage />);

        await waitForProfile();
        expect(localStorage.getItem('profile_mock:user-1')).toBeNull();
    });
});

describe('аватар', () => {
    it('uploads a photo as multipart with progress state and shows it without reloading', async () => {
        setSession('teacher'); mockMe();
        let release: () => void = () => {};
        const uploads: string[] = [];
        server.use(http.put(AVATAR, async ({ request }) => {
            uploads.push(((await request.formData()).get('file') as File).name);
            await new Promise<void>(resolve => { release = resolve; });
            return HttpResponse.json({ avatarUpdatedAt: '2026-11-30T10:00:00Z' });
        }));
        const user = userEvent.setup({ applyAccept: false });
        renderPage(<ProfilePage />);
        await waitForProfile();
        const dialog = await openEditor(user);

        await user.upload(within(dialog).getByTestId('avatar-input'), new File(['png'], 'me.png', { type: 'image/png' }));
        expect(await within(dialog).findByRole('progressbar', { name: 'Загрузка фото' })).toBeInTheDocument();
        expect(within(dialog).getByRole('button', { name: 'Закрыть' })).toBeDisabled();
        await waitFor(() => expect(uploads).toEqual(['me.png']));
        release();

        expect(await within(dialog).findByText('Фото обновлено')).toBeInTheDocument();
        await waitFor(() => expect(screen.getByRole('img', { name: 'Фото: Иван Петров' })).toHaveAttribute('src', expect.stringMatching(/^blob:/)));
        expect(within(dialog).getByRole('button', { name: /Заменить фото/ })).toBeInTheDocument();
    });

    it('rejects a file larger than 1 MB before sending', async () => {
        setSession('teacher'); mockMe();
        const user = userEvent.setup({ applyAccept: false });
        renderPage(<ProfilePage />);
        await waitForProfile();
        const dialog = await openEditor(user);

        const big = new File([new Uint8Array(1024 * 1024 + 1)], 'big.jpg', { type: 'image/jpeg' });
        await user.upload(within(dialog).getByTestId('avatar-input'), big);

        expect(within(dialog).getByRole('alert')).toHaveTextContent('Файл больше 1 МБ');
        expect(within(dialog).queryByRole('button', { name: 'Повторить' })).not.toBeInTheDocument();
    });

    it('rejects an unsupported type before sending', async () => {
        setSession('teacher'); mockMe();
        const user = userEvent.setup({ applyAccept: false });
        renderPage(<ProfilePage />);
        await waitForProfile();
        const dialog = await openEditor(user);

        await user.upload(within(dialog).getByTestId('avatar-input'), new File(['gif'], 'cat.gif', { type: 'image/gif' }));

        expect(within(dialog).getByRole('alert')).toHaveTextContent('Выберите JPG, PNG или WebP');
        expect(within(dialog).getByTestId('avatar-input')).toHaveAttribute('accept', 'image/jpeg,image/png,image/webp');
    });

    it('offers retry after a failed upload without losing the form', async () => {
        setSession('teacher'); mockMe();
        let attempt = 0;
        server.use(http.put(AVATAR, () => (++attempt === 1 ? HttpResponse.error() : HttpResponse.json({ avatarUpdatedAt: '2026-11-30T10:00:00Z' }))));
        const user = userEvent.setup({ applyAccept: false });
        renderPage(<ProfilePage />);
        await waitForProfile();
        const dialog = await openEditor(user);

        await user.type(within(dialog).getByLabelText('О себе'), 'Не потеряется');
        await user.upload(within(dialog).getByTestId('avatar-input'), new File(['jpg'], 'me.jpg', { type: 'image/jpeg' }));

        expect(await within(dialog).findByRole('alert')).toHaveTextContent('Нет связи с сервером');
        await user.click(within(dialog).getByRole('button', { name: 'Повторить' }));

        expect(await within(dialog).findByText('Фото обновлено')).toBeInTheDocument();
        expect(attempt).toBe(2);
        expect(within(dialog).getByLabelText('О себе')).toHaveValue('Не потеряется');
    });

    it('maps a server rejection to a clear message', async () => {
        setSession('teacher'); mockMe();
        server.use(http.put(AVATAR, () => HttpResponse.json({ code: 'avatar.invalid_dimensions', message: 'x' }, { status: 400 })));
        const user = userEvent.setup({ applyAccept: false });
        renderPage(<ProfilePage />);
        await waitForProfile();
        const dialog = await openEditor(user);

        await user.upload(within(dialog).getByTestId('avatar-input'), new File(['png'], 'tiny.png', { type: 'image/png' }));

        expect(await within(dialog).findByRole('alert')).toHaveTextContent('от 64 до 4096 пикселей');
    });

    it('loads the current photo through the authorized route and shows initials after deletion', async () => {
        setSession('teacher');
        mockMe(me({ avatarUpdatedAt: '2026-11-01T09:00:00Z' }));
        const avatarRequests: { version: string | null; auth: string | null }[] = [];
        let deleted = false;
        server.use(
            http.get(`${API}/public/api/v1/user/user-1/avatar`, ({ request }) => {
                avatarRequests.push({ version: new URL(request.url).searchParams.get('v'), auth: request.headers.get('authorization') });
                return new HttpResponse(new Uint8Array([1, 2, 3]), { headers: { 'Content-Type': 'image/png' } });
            }),
            http.delete(AVATAR, () => { deleted = true; return new HttpResponse(null, { status: 204 }); }),
        );
        const user = userEvent.setup();
        renderPage(<ProfilePage />);

        await waitFor(() => expect(screen.getByRole('img', { name: 'Фото: Иван Петров' })).toHaveAttribute('src', 'blob:avatar-1'));
        expect(avatarRequests).toHaveLength(1);
        expect(avatarRequests[0].version).toBe('2026-11-01T09:00:00Z');
        expect(avatarRequests[0].auth).toMatch(/^Bearer /);

        const dialog = await openEditor(user);
        await user.click(within(dialog).getByRole('button', { name: 'Удалить фото' }));

        expect(await within(dialog).findByText('Фото удалено')).toBeInTheDocument();
        expect(deleted).toBe(true);
        expect(screen.queryByRole('img', { name: 'Фото: Иван Петров' })).not.toBeInTheDocument();
        expect(screen.getAllByText('ИП').length).toBeGreaterThan(0);
        expect(within(dialog).getByRole('button', { name: /Загрузить фото/ })).toBeInTheDocument();
    });

    it('falls back to initials when the photo cannot be loaded', async () => {
        setSession('teacher');
        mockMe(me({ avatarUpdatedAt: '2026-11-01T09:00:00Z' }));
        server.use(http.get(`${API}/public/api/v1/user/user-1/avatar`, () => HttpResponse.json({ code: 'resource.not_found' }, { status: 404 })));
        renderPage(<ProfilePage />);

        await waitForProfile();
        await waitFor(() => expect(screen.getAllByText('ИП').length).toBeGreaterThan(0));
        expect(screen.queryByRole('img')).not.toBeInTheDocument();
    });
});
