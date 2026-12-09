import { act, render, screen, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import userEvent from '@testing-library/user-event';
import { beforeAll, describe, it, expect, vi } from 'vitest';
import { http, HttpResponse } from 'msw';
import LabDetailPage from './LabDetailPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { setSession } from '../../test/helpers/session';
import { labDetail } from '../../test/fixtures';

// Ленивые диалоги CB-21 грузятся заранее: иначе под полным прогоном модуль компилируется внутри теста дольше его лимита
beforeAll(async () => {
    await Promise.all([
        import('../../features/labLifecycle/CopyLabsDialog'),
        import('../../features/labLifecycle/LabActionDialog'),
    ]);
}, 30_000);

function RouteWithSearch() {
    const location = useLocation();
    return <output aria-label="Route with search">{location.pathname}{location.search}</output>;
}

it.each(['student', 'teacher'])('loads role-specific detail and navigates as %s', async role => {
    setSession(role); server.use(http.get(`${API}/public/api/v1/${role === 'teacher' ? 'teacher/' : ''}laboratories/lab-1`, () => HttpResponse.json(labDetail)));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
    expect(await screen.findByText('Изучите сеть')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Удалить лабораторную' })).not.toBeInTheDocument();
    await userEvent.setup().click(screen.getByRole('button', { name: role === 'teacher' ? /Редактировать/ : 'Сдать отчёт' }));
    expect(screen.getByLabelText('Current route')).toHaveTextContent(role === 'teacher' ? '/labs/lab-1/edit' : '/labs/lab-1/report');
});

it('asks a question about this work by its id, not by its title (С10)', async () => {
    setSession(); server.use(http.get(`${API}/public/api/v1/laboratories/lab-1`, () => HttpResponse.json(labDetail)));
    render(<MemoryRouter initialEntries={['/labs/lab-1']}><Routes>
        <Route path="/labs/:labId" element={<LabDetailPage />} />
        <Route path="*" element={<RouteWithSearch />} />
    </Routes></MemoryRouter>);
    await userEvent.setup().click(await screen.findByRole('button', { name: 'Задать вопрос' }));
    expect(screen.getByLabelText('Route with search')).toHaveTextContent('/questions/new?labId=lab-1');
});

it('blocks upload after deadline', async () => {
    setSession(); server.use(http.get(`${API}/public/api/v1/laboratories/lab-1`, () => HttpResponse.json({ ...labDetail, deadlineAtUtc: '2000-01-01' })));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
    expect(await screen.findByRole('button', { name: 'Сдать отчёт' })).toBeDisabled();
    expect(screen.getByText(/Срок сдачи истёк .* Напишите преподавателю/)).toBeInTheDocument();
});
it('shows the task as selectable text, the status track and one main action by state (m05)', async () => {
    setSession();
    server.use(http.get(`${API}/public/api/v1/laboratories/lab-1`, () => HttpResponse.json({
        ...labDetail, hasFlag: true, flagAlreadySubmitted: true, reportStatus: 3, environmentUrl: 'http://lab-1.local:8080', credentials: 'guest / secret',
    })));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
    const description = await screen.findByText('Изучите сеть');
    // Описание — обычный текст, а не ссылка на отчёт
    expect(description.closest('a')).toBeNull();
    const track = screen.getByRole('list', { name: 'Ход работы' });
    expect(within(track).getAllByRole('listitem').map(item => item.textContent)).toEqual(['✓Флаг', '✓Отчёт сдан', '3Нужны правки', '4Принят']);
    expect(within(track).getByText('Нужны правки').closest('li')).toHaveAttribute('aria-current', 'step');
    expect(screen.getAllByRole('button', { name: 'Загрузить исправленную версию' })).toHaveLength(1);
    const stand = screen.getByRole('region', { name: 'Учебный стенд' });
    expect(within(stand).getByRole('link', { name: 'http://lab-1.local:8080' })).toHaveAttribute('rel', 'noopener noreferrer');
    expect(within(stand).getByText('guest')).toBeInTheDocument();
    expect(within(stand).getByText('secret')).toBeInTheDocument();
});
it('shows load failure', async () => {
    setSession(); server.use(http.get(`${API}/public/api/v1/laboratories/lab-1`, () => HttpResponse.error()));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1'); expect(await screen.findByText('Не удалось загрузить лабораторную работу')).toBeInTheDocument();
});

it('opens hints and retries an incorrect flag without losing the laboratory', async () => {
    setSession(); let body: unknown; let calls = 0;
    server.use(http.get(`${API}/public/api/v1/laboratories/lab-1`, () => HttpResponse.json({
        ...labDetail, hasFlag: true,
        hints: [{ id: 'h1', orderNumber: 1, title: 'Подсказка', penaltyPoints: 2, isOpened: false, text: null }]
    })),
        http.post(`${API}/public/api/v1/laboratories/lab-1/hints/h1/open`, () => HttpResponse.json({ text: 'Проверьте порты', penaltyPoints: 2 })),
        http.post(`${API}/public/api/v1/laboratories/lab-1/flag`, async ({ request }) => { body = await request.json(); return HttpResponse.json({ isCorrect: ++calls > 1, message: 'Неверный флаг', earnedPoints: 8 }); }));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1'); const user = userEvent.setup();
    // Цена видна до открытия (макет m05)
    await user.click(await screen.findByRole('button', { name: 'Подсказка 1 · «Подсказка»: Открыть за −2 балла' }));
    // CB-23: подсказка со штрафом открывается после подтверждения
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Открыть за −2' }));
    expect(await screen.findByText('Проверьте порты')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Сдать флаг' })).toBeDisabled();
    await user.type(screen.getByPlaceholderText('Введите флаг...'), ' wrong ');
    await user.click(screen.getByRole('button', { name: 'Сдать флаг' })); expect(await screen.findByText('Неверный флаг')).toBeInTheDocument();
    await user.clear(screen.getByPlaceholderText('Введите флаг...')); await user.type(screen.getByPlaceholderText('Введите флаг...'), ' correct{Enter}');
    expect(await screen.findByText('Флаг принят')).toBeInTheDocument(); expect(body).toEqual({ flag: 'correct' });
});

it.each(['student', 'teacher'])('labels the stand address and declines points correctly on the desktop card as %s', async role => {
    // CB-4: на стенде адрес стенда был подписан «Цель:», а штраф — «-2 баллов»
    setSession(role);
    server.use(http.get(`${API}/public/api/v1/${role === 'teacher' ? 'teacher/' : ''}laboratories/lab-1`, () => HttpResponse.json({
        ...labDetail, maxPoints: 2, environmentUrl: 'https://stand.example.test', credentials: 'student / student',
        hints: [{ id: 'h1', orderNumber: 1, title: 'Порты', penaltyPoints: 2, isOpened: false, text: role === 'teacher' ? 'Сканируйте' : null }],
    })));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
    const link = await screen.findByRole('link', { name: 'https://stand.example.test' });
    expect(link.parentElement).toHaveTextContent('Адрес стенда:');
    // «Цель:» допустима как подпись цели работы, но не как подпись адреса стенда (дефект CB-4)
    expect(link.parentElement).not.toHaveTextContent('Цель:');
    expect(screen.getByText('Учётные данные:')).toBeInTheDocument();
    expect(screen.getByText(role === 'teacher' ? 'Штраф: 2 балла' : '−2 балла')).toBeInTheDocument();
    expect(screen.getAllByText('2 балла').length).toBeGreaterThan(0);
    expect(screen.queryByText(/2 баллов/)).not.toBeInTheDocument();
});

const DETAIL = `${API}/public/api/v1/laboratories/lab-1`;
const FLAG = `${DETAIL}/flag`;
const attempts = (over: object = {}) => ({ maxAttempts: 10, remainingAttempts: 10, isLocked: false, retryAfterSeconds: null, unlockAtUtc: null, ...over });
const flagLab = (flagAttempts: object | null = attempts(), over: object = {}) => ({ ...labDetail, hasFlag: true, flagAttempts, ...over });
const flagInput = () => screen.getByLabelText('Флаг');
const submitButton = () => screen.getByRole('button', { name: 'Сдать флаг' });
const useClock = () => vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval', 'Date'] });
const tick = (ms: number) => act(() => { vi.advanceTimersByTime(ms); });

it('shows the remaining attempts from the server in a polite live region', async () => {
    setSession(); server.use(http.get(DETAIL, () => HttpResponse.json(flagLab(attempts({ remainingAttempts: 7 })))));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
    const counter = await screen.findByText('Попыток осталось: 7 из 10');
    expect(counter).toHaveAttribute('aria-live', 'polite');
    expect(flagInput()).toHaveAttribute('aria-describedby', expect.stringContaining(counter.id));
});

it('counts down after a wrong flag, keeps the typed value and warns when few attempts are left', async () => {
    setSession(); server.use(http.get(DETAIL, () => HttpResponse.json(flagLab(attempts({ remainingAttempts: 3 })))),
        http.post(FLAG, () => HttpResponse.json({ isCorrect: false, message: 'Флаг неверный', earnedPoints: 0, status: 'InProgress', remainingAttempts: 2, retryAfterSeconds: null })));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1'); const user = userEvent.setup();
    await user.type(await screen.findByLabelText('Флаг'), 'neo-nope{Enter}');
    expect(await screen.findByRole('alert')).toHaveTextContent('Флаг неверный');
    expect(screen.getByText('Попыток осталось: 2 из 10')).toHaveClass('lab-detail-flag-attempts--low');
    expect(flagInput()).toHaveValue('neo-nope'); expect(flagInput()).toHaveAttribute('aria-invalid', 'true');
});

it('locks after the last wrong attempt and counts down from the unlock time', async () => {
    setSession(); useClock();
    server.use(http.get(DETAIL, () => HttpResponse.json(flagLab(attempts({ remainingAttempts: 1 })))),
        http.post(FLAG, () => HttpResponse.json({ isCorrect: false, message: 'Флаг неверный', earnedPoints: 0, status: 'InProgress', remainingAttempts: 0, retryAfterSeconds: 900 })));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1'); const user = userEvent.setup();
    await user.type(await screen.findByLabelText('Флаг'), 'neo-last{Enter}');
    expect(await screen.findByText('Попытки закончились')).toBeInTheDocument();
    expect(screen.getByText('15:00')).toBeInTheDocument();
    expect(flagInput()).toBeDisabled(); expect(submitButton()).toBeDisabled();
    expect(flagInput()).toHaveValue('neo-last');
    tick(1000); expect(screen.getByText('14:59')).toBeInTheDocument();
});

it('turns a 429 into the lock state without losing the typed flag', async () => {
    setSession(); useClock();
    server.use(http.get(DETAIL, () => HttpResponse.json(flagLab(attempts({ remainingAttempts: 4 })))),
        http.post(FLAG, () => HttpResponse.json({ code: 'laboratory_flag.attempts_exceeded', message: 'Слишком много неверных попыток', remainingAttempts: 0, retryAfterSeconds: 65, unlockAtUtc: null }, { status: 429 })));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1'); const user = userEvent.setup();
    await user.type(await screen.findByLabelText('Флаг'), 'neo-x{Enter}');
    expect(await screen.findByText('1:05')).toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(flagInput()).toBeDisabled(); expect(flagInput()).toHaveValue('neo-x');
    expect(screen.getByText(/Попытки закончились\. Сдача флага откроется в/)).toHaveClass('lab-detail-visually-hidden');
});

it('restores the lock after reload, does not drift in a background tab and unlocks from the server state', async () => {
    setSession(); useClock(); let loads = 0;
    server.use(http.get(DETAIL, () => HttpResponse.json(++loads === 1
        ? flagLab(attempts({ remainingAttempts: 0, isLocked: true, retryAfterSeconds: 125 }))
        : flagLab(attempts({ remainingAttempts: 1 })))));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
    expect(await screen.findByText('2:05')).toBeInTheDocument();
    expect(flagInput()).toBeDisabled();
    // Вкладка в фоне: интервал не срабатывал минуту, при возвращении остаток считается от момента разблокировки
    act(() => { vi.setSystemTime(Date.now() + 60_000); document.dispatchEvent(new Event('visibilitychange')); });
    expect(screen.getByText('1:05')).toBeInTheDocument();
    tick(65_000);
    expect(await screen.findByText('Попыток осталось: 1 из 10')).toBeInTheDocument();
    expect(flagInput()).toBeEnabled(); expect(loads).toBe(2);
});

it('blocks double submission while the request is in flight', async () => {
    setSession(); let posts = 0; let release: () => void = () => {};
    server.use(http.get(DETAIL, () => HttpResponse.json(flagLab())),
        http.post(FLAG, async () => { posts++; await new Promise<void>(resolve => { release = resolve; });
            return HttpResponse.json({ isCorrect: false, message: 'Флаг неверный', earnedPoints: 0, status: 'InProgress', remainingAttempts: 9 }); }));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1'); const user = userEvent.setup();
    await user.type(await screen.findByLabelText('Флаг'), 'neo-x');
    await user.click(submitButton());
    const sending = await screen.findByRole('button', { name: 'Отправка...' });
    expect(sending).toBeDisabled();
    await user.type(flagInput(), '{Enter}'); await user.click(sending);
    release();
    expect(await screen.findByText('Попыток осталось: 9 из 10')).toBeInTheDocument();
    expect(posts).toBe(1);
});

it('explains a network failure and keeps the flag for a retry', async () => {
    setSession(); server.use(http.get(DETAIL, () => HttpResponse.json(flagLab())), http.post(FLAG, () => HttpResponse.error()));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1'); const user = userEvent.setup();
    await user.type(await screen.findByLabelText('Флаг'), 'neo-x{Enter}');
    expect(await screen.findByRole('alert')).toHaveTextContent('Не удалось отправить флаг. Проверьте подключение и попробуйте ещё раз');
    expect(flagInput()).toHaveValue('neo-x'); expect(submitButton()).toBeEnabled();
});

it('shows the accepted state with points instead of the form', async () => {
    setSession(); server.use(http.get(DETAIL, () => HttpResponse.json(flagLab(attempts({ remainingAttempts: null }), { flagAlreadySubmitted: true, earnedPoints: 12 }))));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
    const accepted = await screen.findByRole('status');
    expect(within(accepted).getByText('Флаг принят')).toBeInTheDocument();
    expect(within(accepted).getByText('12 баллов начислено')).toBeInTheDocument();
    expect(screen.queryByLabelText('Флаг')).not.toBeInTheDocument();
});

it('shows the personal stand key with copy and instructions only for personal flags', async () => {
    setSession();
    const standKey = '14b19b3d17501a8d9b46b3df33d7c6806c65b0fa0bb651706636dc7ad901a347';
    server.use(http.get(`${API}/public/api/v1/laboratories/lab-1`, () => HttpResponse.json({
        ...labDetail, hasFlag: true, flagMode: 1, flagTemplate: 'NEO{%s}', standKey,
    })));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
    const user = userEvent.setup();
    const writeText = vi.spyOn(navigator.clipboard, 'writeText').mockResolvedValue();
    const card = await screen.findByRole('region', { name: 'Ключ стенда' });
    expect(within(card).getByText(standKey)).toBeInTheDocument();
    expect(within(card).getByText('NEO{…}')).toBeInTheDocument();
    expect(within(card).getAllByRole('listitem')).toHaveLength(3);
    await user.click(within(card).getByRole('button', { name: 'Скопировать ключ стенда' }));
    expect(writeText).toHaveBeenCalledWith(standKey);
    expect(within(card).getByRole('status')).toHaveTextContent('скопировано');
});

it('explains a missing stand key and hides the card for a shared flag', async () => {
    setSession();
    server.use(http.get(`${API}/public/api/v1/laboratories/lab-1`, () => HttpResponse.json({
        ...labDetail, hasFlag: true, flagMode: 1, flagTemplate: 'NEO{%s}', standKey: null,
    })));
    const { unmount } = renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
    expect(await screen.findByRole('alert')).toHaveTextContent('Ключ стенда сейчас недоступен');
    unmount();

    server.use(http.get(`${API}/public/api/v1/laboratories/lab-1`, () => HttpResponse.json({
        ...labDetail, hasFlag: true, flagMode: 0, flagTemplate: null, standKey: null,
    })));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
    expect(await screen.findByText('Изучите сеть')).toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Ключ стенда' })).not.toBeInTheDocument();
});

it('opens the teacher view of a work for an administrator (K-1)', async () => {
    setSession('admin');
    server.use(http.get(`${API}/public/api/v1/teacher/laboratories/lab-1`, () => HttpResponse.json({ ...labDetail })));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
    expect(await screen.findByRole('button', { name: 'Редактировать' })).toBeEnabled();
});

describe('teacher archive and copy (CB-21)', () => {
    const teacherDetail = (extra: object) => {
        setSession('teacher');
        server.use(http.get(`${API}/public/api/v1/teacher/laboratories/lab-1`, () => HttpResponse.json({ ...labDetail, ...extra })));
    };

    it('shows the archive state, blocks editing and restores the work', async () => {
        teacherDetail({ archivedAtUtc: '2026-06-30T12:00:00Z' });
        server.use(http.post(`${API}/public/api/v1/teacher/laboratories/lab-1/unarchive`,
            () => HttpResponse.json({ id: 'lab-1', isArchived: false, archivedAtUtc: null })));
        renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
        const user = userEvent.setup();
        expect(await screen.findByRole('heading', { name: 'Работа в архиве' })).toBeInTheDocument();
        expect(screen.getByText(/30 июня 2026/)).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Редактировать' })).toBeDisabled();
        await user.click(screen.getByRole('button', { name: 'Вернуть из архива' }));
        await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Вернуть' }));
        expect(await screen.findByRole('status')).toHaveTextContent('Работа возвращена из архива');
        expect(screen.queryByRole('heading', { name: 'Работа в архиве' })).not.toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Редактировать' })).toBeEnabled();
        expect(screen.getByRole('button', { name: 'В архив' })).toBeInTheDocument();
    });

    it('links a copy to its source and opens the copy dialog lazily', async () => {
        teacherDetail({ sourceLaboratoryId: 'src-1', sourceLaboratoryTitle: 'Сети 2025' });
        server.use(http.get(`${API}/public/api/v1/teacher/groups`, () => HttpResponse.json([])),
            http.get(`${API}/public/api/v1/teacher/laboratories/src-1`, () => HttpResponse.json({ ...labDetail, id: 'src-1', title: 'Сети 2025', description: 'Старое условие' })));
        renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
        const user = userEvent.setup();
        expect(await screen.findByText('Скопировано из')).toBeInTheDocument();
        await user.click(screen.getByRole('button', { name: 'Скопировать в новый период' }));
        // Окно грузится лениво вместе с календарём выбора даты: под сбором покрытия это дольше секунды
        const dialog = await screen.findByRole('dialog', { name: 'Скопировать в новый период' }, { timeout: 10_000 });
        expect(within(dialog).getByRole('radio', { name: 'Без срока' })).toBeChecked();
        await user.click(within(dialog).getByRole('button', { name: 'Отмена' }));
        await user.click(screen.getByRole('button', { name: '«Сети 2025»' }));
        expect(await screen.findByText('Старое условие')).toBeInTheDocument();
        expect(screen.queryByText('Скопировано из')).not.toBeInTheDocument();
    }, 15_000); // ждёт ленивый диалог до 10 с — лимит теста должен быть больше
});

describe('manual (методичка) in the work card', () => {
    const manual = { id: 'm1', fileName: 'Методичка ЛР-5.pdf', contentType: 'application/pdf', sizeBytes: 2048 };

    it('lets the assigned student download the manual from the card by the student route', async () => {
        setSession();
        let downloads = 0;
        vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:manual');
        vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => undefined);
        server.use(http.get(`${API}/public/api/v1/laboratories/lab-1`, () => HttpResponse.json({ ...labDetail, manual })),
            http.get(`${API}/public/api/v1/laboratories/lab-1/manual`, () => { downloads++; return new HttpResponse('%PDF-1.7', { headers: { 'Content-Type': 'application/pdf' } }); }));
        renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
        const section = await screen.findByRole('region', { name: 'Методичка' });
        expect(within(section).getByText('Методичка ЛР-5.pdf')).toBeInTheDocument();
        expect(within(section).getByText('2 КБ')).toBeInTheDocument();
        expect(within(section).getByRole('button', { name: 'Предпросмотр' })).toBeInTheDocument();
        await userEvent.setup().click(within(section).getByRole('button', { name: 'Скачать Методичка ЛР-5.pdf' }));
        await vi.waitFor(() => expect(downloads).toBe(1));
    });

    it('shows no manual block for an old work without one', async () => {
        setSession();
        server.use(http.get(`${API}/public/api/v1/laboratories/lab-1`, () => HttpResponse.json(labDetail)));
        renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
        expect(await screen.findByText('Изучите сеть')).toBeInTheDocument();
        expect(screen.queryByRole('region', { name: 'Методичка' })).not.toBeInTheDocument();
    });

    it('shows the teacher the saved manual in the card', async () => {
        setSession('teacher');
        server.use(http.get(`${API}/public/api/v1/teacher/laboratories/lab-1`, () => HttpResponse.json({ ...labDetail, manual })));
        renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
        const section = await screen.findByRole('region', { name: 'Методичка' });
        expect(within(section).getByText('Методичка ЛР-5.pdf')).toBeInTheDocument();
    });
});

describe('no dead ends on the way to the own report (встреча 04.12)', () => {
    it.each([1, 4])('desktop card opens the report that is under review or accepted (status %s)', async status => {
        setSession();
        server.use(http.get(`${API}/public/api/v1/laboratories/lab-1`, () => HttpResponse.json({
            ...labDetail, reportStatus: status, allowReportUpload: false, report: { reportId: 'r1', status },
        })));
        renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
        await userEvent.setup().click(await screen.findByRole('button', { name: 'Открыть отчёт' }));
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/labs/lab-1/report');
    });

    it('after the deadline a returned report still opens instead of a disabled upload', async () => {
        setSession();
        server.use(http.get(`${API}/public/api/v1/laboratories/lab-1`, () => HttpResponse.json({
            ...labDetail, deadlineAtUtc: '2000-01-01T00:00:00Z', reportStatus: 3, allowReportUpload: true, report: { reportId: 'r1', status: 3 },
        })));
        renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
        const open = await screen.findByRole('button', { name: 'Открыть отчёт' });
        expect(open).toBeEnabled();
        expect(screen.queryByRole('button', { name: 'Загрузить исправление' })).not.toBeInTheDocument();
    });

    it('a failed card load offers retry and the way back to the list', async () => {
        setSession();
        let calls = 0;
        server.use(http.get(`${API}/public/api/v1/laboratories/lab-1`, () => ++calls === 1
            ? HttpResponse.json({ code: 'server.internal_error', message: 'x' }, { status: 500 })
            : HttpResponse.json(labDetail)));
        renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
        expect(await screen.findByRole('button', { name: 'Лабораторные' })).toBeInTheDocument();
        await userEvent.setup().click(screen.getByRole('button', { name: 'Повторить' }));
        expect(await screen.findByText('Изучите сеть')).toBeInTheDocument();
    });
});

it.each(['student', 'teacher'])('makes addresses in the task description and goal clickable for %s (ANNA-3)', async role => {
    setSession(role);
    server.use(http.get(`${API}/public/api/v1/${role === 'teacher' ? 'teacher/' : ''}laboratories/lab-1`, () => HttpResponse.json({
        ...labDetail, description: 'Материалы: https://docs.example.org/net.', goal: 'Сверьтесь с https://goal.example.org/check',
    })));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
    const material = await screen.findByRole('link', { name: 'https://docs.example.org/net' });
    expect(material).toHaveAttribute('target', '_blank');
    expect(material.getAttribute('rel')).toContain('noopener');
    expect(screen.getByRole('link', { name: 'https://goal.example.org/check' })).toHaveAttribute('href', 'https://goal.example.org/check');
});

it('leads the teacher from the work card to the reports of this work', async () => {
    setSession('teacher');
    server.use(http.get(`${API}/public/api/v1/teacher/laboratories/lab-1`, () => HttpResponse.json(labDetail)));
    render(<MemoryRouter initialEntries={['/labs/lab-1']}><Routes>
        <Route path="/labs/:labId" element={<LabDetailPage />} />
        <Route path="*" element={<RouteWithSearch />} />
    </Routes></MemoryRouter>);
    await userEvent.setup().click(await screen.findByRole('link', { name: 'Отчёты по работе' }));
    expect(screen.getByLabelText('Route with search')).toHaveTextContent('/teacher/reports?tab=all&lab=lab-1');
});

it('names the report step as a task until the report is handed in', async () => {
    setSession();
    server.use(http.get(`${API}/public/api/v1/laboratories/lab-1`, () => HttpResponse.json({ ...labDetail, hasFlag: false, reportStatus: 0 })));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
    const track = await screen.findByRole('list', { name: 'Ход работы' });
    const current = within(track).getAllByRole('listitem').find(item => item.getAttribute('aria-current') === 'step');
    expect(current).toHaveTextContent('Сдать отчёт');
    expect(track).not.toHaveTextContent('Отчёт сдан');
});

it('shows the teacher comment on the work card while the report waits for a fix, with a working link', async () => {
    setSession();
    server.use(http.get(`${API}/public/api/v1/laboratories/lab-1`, () => HttpResponse.json({
        ...labDetail, reportStatus: 3, report: { reportId: 'r1', status: 3, teacherComment: 'Добавьте вывод, образец: https://example.org/guide' },
    })));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
    const card = await screen.findByRole('region', { name: 'Комментарий преподавателя' });
    expect(card).toHaveTextContent('«Добавьте вывод, образец: https://example.org/guide»');
    expect(within(card).getByRole('link', { name: 'https://example.org/guide' })).toHaveAttribute('target', '_blank');
});

it('does not show an old comment once the report is accepted', async () => {
    setSession();
    server.use(http.get(`${API}/public/api/v1/laboratories/lab-1`, () => HttpResponse.json({
        ...labDetail, reportStatus: 4, report: { reportId: 'r1', status: 4, teacherComment: 'Отлично' },
    })));
    renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');
    await screen.findByRole('list', { name: 'Ход работы' });
    expect(screen.queryByRole('region', { name: 'Комментарий преподавателя' })).not.toBeInTheDocument();
});

it.each(['student', 'teacher'])('leads the %s from the work card to the questions about this work', async role => {
    setSession(role);
    server.use(http.get(`${API}/public/api/v1/${role === 'teacher' ? 'teacher/' : ''}laboratories/lab-1`, () => HttpResponse.json(labDetail)));
    render(<MemoryRouter initialEntries={['/labs/lab-1']}><Routes>
        <Route path="/labs/:labId" element={<LabDetailPage />} />
        <Route path="*" element={<RouteWithSearch />} />
    </Routes></MemoryRouter>);
    const name = role === 'teacher' ? 'Вопросы студентов по работе' : 'Мои вопросы по этой работе';
    await userEvent.setup().click(await screen.findByRole('link', { name }));
    expect(screen.getByLabelText('Route with search')).toHaveTextContent('/questions?labId=lab-1');
});
