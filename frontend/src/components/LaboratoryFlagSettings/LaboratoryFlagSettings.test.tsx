import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { http, HttpResponse } from 'msw';
import LabCreatePage from '../../pages/LabCreatePage/LabCreatePage';
import LabEditPage from '../../pages/LabEditPage/LabEditPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { labDetail } from '../../test/fixtures';
import { FLAG_TEXT, flagSettingsErrors, flagSettingsPayload, validateFlagTemplate } from './flagSettings';
import { SECRET_TEXT } from './secretText';
import { FOREIGN_TEXT } from './foreignText';

// Сценарии проходят форму целиком (много ввода): под параллельной нагрузкой 5 с по умолчанию не хватает
vi.setConfig({ testTimeout: 20_000 });

const LAB = `${API}/public/api/v1/teacher/laboratories/lab-1`;
const SECRET = 'a'.repeat(64);
const NEW_SECRET = 'b'.repeat(64);
const personalLab = { ...labDetail, hasFlag: true, flagMode: 1, flagTemplate: 'CTF[%s]', hasFlagSecret: true };
const attempt = (index: number) => ({
    attemptId: `a${index}`, studentId: 's1', studentFullName: 'Иван Петров', studentGroupName: 'РИ-1',
    ownerId: 's2', ownerFullName: 'Анна Смирнова', attemptedAtUtc: '2026-11-30T09:15:00Z',
});

beforeEach(() => {
    server.use(http.get(`${API}/public/api/v1/teacher/groups`, () => HttpResponse.json([])),
        http.get(`${API}/public/api/v1/teacher/laboratories/blocks`, () => HttpResponse.json(['Сети'])));
});

describe('validateFlagTemplate', () => {
    it.each(['NEO{%s}', '%s', 'CTF[%s]-lab.1/a:b@c#d!e+f=g(h)'])('accepts %s', template => {
        expect(validateFlagTemplate(template)).toBeNull();
    });
    it.each([
        ['NEO{}', FLAG_TEXT.errorTemplatePlaceholder],
        ['NEO{%s}{%s}', FLAG_TEXT.errorTemplatePlaceholder],
        ['NEO {%s}', FLAG_TEXT.errorTemplateSymbols],
        ['ФЛАГ{%s}', FLAG_TEXT.errorTemplateSymbols],
        ['NEO{%%s}', FLAG_TEXT.errorTemplateSymbols],
        ['s', FLAG_TEXT.errorTemplateLength],
        [`${'a'.repeat(99)}%s`, FLAG_TEXT.errorTemplateLength],
    ])('rejects %s', (template, error) => {
        expect(validateFlagTemplate(template)).toBe(error);
    });
    it('builds the payload and keeps an existing static flag', () => {
        const value = { hasFlag: true, flagMode: 0 as const, expectedFlag: '  ', flagTemplate: 'NEO{%s}' };
        expect(flagSettingsErrors(value, true)).toEqual({});
        expect(flagSettingsErrors(value, false)).toEqual({ expectedFlag: FLAG_TEXT.errorExpectedFlag });
        expect(flagSettingsPayload(value)).toEqual({ hasFlag: true, flagMode: 0, expectedFlag: null, flagTemplate: null });
        expect(flagSettingsPayload({ ...value, hasFlag: false, flagMode: 1 })).toMatchObject({ hasFlag: false, flagMode: 0 });
    });
});

type User = ReturnType<typeof userEvent.setup>;
const next = (user: User) => user.click(screen.getByRole('button', { name: /^Дальше/ }));

/** Мастер работы (m12): основное и задание, затем шаг «Флаг». */
async function fillRequired(user: User) {
    await user.type(screen.getByLabelText(/^Название/), 'Работа');
    await user.type(screen.getByLabelText(/^Блок/), 'Сети');
    await user.type(screen.getByLabelText(/^Максимум баллов/), '10');
    await next(user);
    await user.type(screen.getByLabelText(/^Задание/), 'Описание');
    await next(user);
}

/** С шага «Флаг» через «Группы и сроки» к предпросмотру и сохранению; при draft — без публикации. */
async function saveFromFlagStep(user: User, draft = false) {
    await next(user);
    if (draft) await user.click(screen.getByRole('checkbox', { name: 'Опубликовать сразу после сохранения' }));
    await next(user);
    await user.click(screen.getByRole('button', { name: /^(Создать работу|Сохранить изменения)$/ }));
}

/** Правка: от загрузки до шага «Флаг». */
async function openFlagStep(user: User) {
    await screen.findByDisplayValue(labDetail.title);
    await next(user);
    await next(user);
}

describe('создание работы', () => {
    it('requires a static flag before sending and then sends it', async () => {
        let body: unknown; let calls = 0;
        server.use(http.post(`${API}/public/api/v1/teacher/laboratories`, async ({ request }) => {
            calls++; body = await request.json(); return HttpResponse.json({ id: 'new' });
        }));
        renderPage(<LabCreatePage />);
        const user = userEvent.setup();
        await fillRequired(user);
        await user.click(screen.getByRole('checkbox', { name: FLAG_TEXT.hasFlag }));
        expect(screen.getByRole('radio', { name: new RegExp(FLAG_TEXT.staticMode) })).toBeChecked();
        await next(user);
        expect(await screen.findByText(FLAG_TEXT.errorExpectedFlag)).toBeInTheDocument();
        expect(screen.getByRole('textbox', { name: /^Флаг/ })).toHaveAttribute('aria-invalid', 'true');
        expect(calls).toBe(0);

        await user.click(screen.getByRole('textbox', { name: /^Флаг/ }));
        await user.paste(' NEO{shared} ');
        await saveFromFlagStep(user);
        expect(await screen.findByLabelText('Current route')).toHaveTextContent('/labs/new');
        expect(body).toMatchObject({ hasFlag: true, flagMode: 0, expectedFlag: 'NEO{shared}', flagTemplate: null });
    });

    it('creates a personal flag laboratory with a validated template', async () => {
        let body: unknown;
        server.use(http.post(`${API}/public/api/v1/teacher/laboratories`, async ({ request }) => {
            body = await request.json(); return HttpResponse.json({ id: 'new' });
        }));
        renderPage(<LabCreatePage />);
        const user = userEvent.setup();
        await fillRequired(user);
        await user.click(screen.getByRole('checkbox', { name: FLAG_TEXT.hasFlag }));
        await user.click(screen.getByRole('radio', { name: new RegExp(FLAG_TEXT.personalMode) }));
        const template = screen.getByLabelText(FLAG_TEXT.template);
        expect(template).toHaveValue('NEO{%s}');
        expect(screen.getByText(FLAG_TEXT.secretAfterSave)).toBeInTheDocument();
        expect(screen.queryByRole('textbox', { name: /^Флаг/ })).not.toBeInTheDocument();

        await user.clear(template);
        await user.type(template, 'NEO{{}');
        await user.tab();
        expect(screen.getByText(FLAG_TEXT.errorTemplatePlaceholder)).toBeInTheDocument();
        await user.clear(template);
        await user.click(template);
        await user.paste('CTF[%s]_web');
        expect(screen.queryByText(FLAG_TEXT.errorTemplatePlaceholder)).not.toBeInTheDocument();
        await saveFromFlagStep(user, true);
        expect(await screen.findByLabelText('Current route')).toHaveTextContent('/labs/new');
        expect(body).toMatchObject({ hasFlag: true, flagMode: 1, expectedFlag: null, flagTemplate: 'CTF[%s]_web', isPublished: false });
    });

    it('shows the server error when personal flags are not configured', async () => {
        server.use(http.post(`${API}/public/api/v1/teacher/laboratories`, () => HttpResponse.json(
            { code: 'laboratory.personal_flags_unavailable', message: 'Персональные флаги не настроены на сервере.' }, { status: 409 })));
        renderPage(<LabCreatePage />);
        const user = userEvent.setup();
        await fillRequired(user);
        await user.click(screen.getByRole('checkbox', { name: FLAG_TEXT.hasFlag }));
        await user.click(screen.getByRole('radio', { name: new RegExp(FLAG_TEXT.personalMode) }));
        await saveFromFlagStep(user);
        expect(await screen.findByText(/Персональные флаги не настроены на сервере. Выберите общий флаг/)).toBeInTheDocument();
        await user.click(screen.getByRole('button', { name: 'Назад' }));
        await user.click(screen.getByRole('button', { name: 'Назад' }));
        expect(screen.getByLabelText(FLAG_TEXT.template)).toHaveValue('NEO{%s}');
    });
});

describe('редактирование работы', () => {
    it('keeps an existing static flag when the field stays empty', async () => {
        let body: unknown;
        server.use(http.get(LAB, () => HttpResponse.json({ ...labDetail, hasFlag: true, flagMode: 0, hasExpectedFlag: true })),
            http.put(LAB, async ({ request }) => { body = await request.json(); return new HttpResponse(null, { status: 204 }); }));
        renderPage(<LabEditPage />, '/labs/:labId/edit', '/labs/lab-1/edit');
        const user = userEvent.setup();
        await openFlagStep(user);
        expect(await screen.findByPlaceholderText(FLAG_TEXT.expectedFlagKeep)).toHaveValue('');
        expect(screen.queryByText(SECRET_TEXT.title)).not.toBeInTheDocument();
        await saveFromFlagStep(user);
        expect(await screen.findByLabelText('Current route')).toHaveTextContent('/labs/lab-1');
        expect(body).toMatchObject({ hasFlag: true, flagMode: 0, expectedFlag: null });
    });

    it('shows, copies and regenerates the secret after confirmation', async () => {
        let regenerated = 0;
        server.use(http.get(LAB, () => HttpResponse.json(personalLab)),
            http.get(`${LAB}/foreign-flag-attempts`, () => HttpResponse.json({ items: [], totalCount: 0, page: 1, pageSize: 20 })),
            http.get(`${LAB}/flag-secret`, () => HttpResponse.json({ secret: SECRET, template: 'CTF[%s]' })),
            http.post(`${LAB}/flag-secret/regenerate`, () => { regenerated++; return HttpResponse.json({ secret: NEW_SECRET, template: 'CTF[%s]' }); }));
        renderPage(<LabEditPage />, '/labs/:labId/edit', '/labs/lab-1/edit');
        const user = userEvent.setup();
        const writeText = vi.spyOn(navigator.clipboard, 'writeText').mockResolvedValue();
        await openFlagStep(user);

        expect(await screen.findByLabelText(FLAG_TEXT.template)).toHaveValue('CTF[%s]');
        expect(screen.queryByText(SECRET)).not.toBeInTheDocument();
        await user.click(screen.getByRole('button', { name: SECRET_TEXT.show }));
        expect(await screen.findByText(SECRET)).toBeInTheDocument();
        await user.click(screen.getByRole('button', { name: 'Скопировать секрет' }));
        expect(writeText).toHaveBeenCalledWith(SECRET);

        await user.click(screen.getByRole('button', { name: SECRET_TEXT.regenerate }));
        const dialog = screen.getByRole('alertdialog', { name: SECRET_TEXT.confirmTitle });
        await user.click(within(dialog).getByRole('button', { name: SECRET_TEXT.cancel }));
        expect(regenerated).toBe(0);

        await user.click(screen.getByRole('button', { name: SECRET_TEXT.regenerate }));
        await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: SECRET_TEXT.confirm }));
        expect(await screen.findByText(NEW_SECRET)).toBeInTheDocument();
        expect(screen.getByText(SECRET_TEXT.regenerated)).toBeInTheDocument();
        expect(regenerated).toBe(1);

        await user.click(screen.getByRole('button', { name: SECRET_TEXT.hide }));
        expect(screen.queryByText(NEW_SECRET)).not.toBeInTheDocument();
    });

    it('explains secret errors and retries', async () => {
        let calls = 0;
        server.use(http.get(LAB, () => HttpResponse.json(personalLab)),
            http.get(`${LAB}/foreign-flag-attempts`, () => HttpResponse.json({ items: [], totalCount: 0, page: 1, pageSize: 20 })),
            http.get(`${LAB}/flag-secret`, () => ++calls === 1
                ? HttpResponse.json({ code: 'laboratory.not_found', message: 'Лабораторная работа не найдена' }, { status: 404 })
                : HttpResponse.json({ secret: SECRET, template: 'CTF[%s]' })),
            http.post(`${LAB}/flag-secret/regenerate`, () => HttpResponse.json({ code: 'server.internal_error', message: 'Error' }, { status: 500 })));
        renderPage(<LabEditPage />, '/labs/:labId/edit', '/labs/lab-1/edit');
        const user = userEvent.setup();
        await openFlagStep(user);
        await user.click(await screen.findByRole('button', { name: SECRET_TEXT.show }));
        expect(await screen.findByText('Лабораторная не найдена или недоступна')).toBeInTheDocument();
        await user.click(screen.getByRole('button', { name: SECRET_TEXT.retry }));
        expect(await screen.findByText(SECRET)).toBeInTheDocument();
        await user.click(screen.getByRole('button', { name: SECRET_TEXT.regenerate }));
        await user.click(screen.getByRole('button', { name: SECRET_TEXT.confirm }));
        expect(await screen.findByText(SECRET_TEXT.regenerateError)).toBeInTheDocument();
        expect(screen.getByText(SECRET)).toBeInTheDocument();
    });

    it('lists foreign flag attempts with paging', async () => {
        const pages: number[] = [];
        server.use(http.get(LAB, () => HttpResponse.json(personalLab)),
            http.get(`${LAB}/foreign-flag-attempts`, ({ request }) => {
                const page = Number(new URL(request.url).searchParams.get('page'));
                pages.push(page);
                return HttpResponse.json({ items: [attempt(page)], totalCount: 2, page, pageSize: 20 });
            }));
        renderPage(<LabEditPage />, '/labs/:labId/edit', '/labs/lab-1/edit');
        const user = userEvent.setup();
        await openFlagStep(user);
        const group = await screen.findByRole('group', { name: FOREIGN_TEXT.title });
        expect(await within(group).findByText('Анна Смирнова')).toBeInTheDocument();
        expect(within(group).getByText('2')).toBeInTheDocument();
        await user.click(within(group).getByRole('button', { name: FOREIGN_TEXT.more }));
        expect(await within(group).findAllByText('Иван Петров')).toHaveLength(2);
        expect(within(group).queryByRole('button', { name: FOREIGN_TEXT.more })).not.toBeInTheDocument();
        expect(pages).toEqual([1, 2]);
    });

    it('shows empty and failed foreign flag lists', async () => {
        let calls = 0;
        server.use(http.get(LAB, () => HttpResponse.json(personalLab)),
            http.get(`${LAB}/foreign-flag-attempts`, () => ++calls === 1
                ? HttpResponse.json({ message: 'Сервер недоступен' }, { status: 500 })
                : HttpResponse.json({ items: [], totalCount: 0, page: 1, pageSize: 20 })));
        renderPage(<LabEditPage />, '/labs/:labId/edit', '/labs/lab-1/edit');
        const user = userEvent.setup();
        await openFlagStep(user);
        expect(await screen.findByText('Сервер недоступен')).toBeInTheDocument();
        await user.click(screen.getByRole('button', { name: FOREIGN_TEXT.retry }));
        expect(await screen.findByText(FOREIGN_TEXT.empty)).toBeInTheDocument();
    });

    it('switching an old static laboratory to personal mode explains when the secret appears', async () => {
        let body: unknown;
        server.use(http.get(LAB, () => HttpResponse.json({ ...labDetail, hasFlag: true, hasExpectedFlag: true })),
            http.put(LAB, async ({ request }) => { body = await request.json(); return new HttpResponse(null, { status: 204 }); }));
        renderPage(<LabEditPage />, '/labs/:labId/edit', '/labs/lab-1/edit');
        const user = userEvent.setup();
        await openFlagStep(user);
        await user.click(await screen.findByRole('radio', { name: new RegExp(FLAG_TEXT.personalMode) }));
        expect(screen.getByText(FLAG_TEXT.secretAfterSave)).toBeInTheDocument();
        expect(screen.queryByRole('button', { name: SECRET_TEXT.show })).not.toBeInTheDocument();
        await saveFromFlagStep(user);
        expect(await screen.findByLabelText('Current route')).toHaveTextContent('/labs/lab-1');
        expect(body).toMatchObject({ hasFlag: true, flagMode: 1, flagTemplate: 'NEO{%s}' });
    });
});
