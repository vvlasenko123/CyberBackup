import { act, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { it, expect } from 'vitest';
import { http, HttpResponse } from 'msw';
import ProgressPage from './ProgressPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { progress, leaderboard } from '../../test/fixtures';
it.each([false, true])('renders progress even if leaderboard fails=%s', async fails => {
    server.use(http.get(`${API}/public/api/v1/laboratories/progress/my`, () => HttpResponse.json(progress)),
        http.get(`${API}/public/api/v1/laboratories/progress/leaderboard`, () => fails ? HttpResponse.error() : HttpResponse.json(leaderboard)));
    renderPage(<ProgressPage />);
    expect(await screen.findByText('50%')).toBeInTheDocument(); expect(screen.getByText('Сети')).toBeInTheDocument();
    // Сбой рейтинга объясняется в его карточке, с повтором; прогресс остаётся на экране
    if (fails) expect(within(await screen.findByRole('alert')).getByRole('button', { name: 'Повторить' })).toBeInTheDocument();
    else expect((await screen.findAllByText('#1')).length).toBeGreaterThan(0);
});
it('shows progress API errors', async () => {
    server.use(http.get(`${API}/public/api/v1/laboratories/progress/my`, () => HttpResponse.json({ message: 'Нет данных' }, { status: 500 })),
        http.get(`${API}/public/api/v1/laboratories/progress/leaderboard`, () => HttpResponse.json(leaderboard)));
    renderPage(<ProgressPage />); expect(await screen.findByText('Нет данных')).toBeInTheDocument();
});
it('handles zero maximum points without invalid progress widths', async () => {
    server.use(http.get(`${API}/public/api/v1/laboratories/progress/my`, () => HttpResponse.json({ ...progress, laboratories: [
        { laboratoryId: 'a', title: 'Без баллов', status: 3, maxPoints: 0, earnedPoints: 0 },
        { laboratoryId: 'b', title: 'Не начата', status: 0, maxPoints: 0, earnedPoints: 0 },
    ] })), http.get(`${API}/public/api/v1/laboratories/progress/leaderboard`, () => HttpResponse.json({ items: [], currentUserRank: 0 })));
    const { container } = renderPage(<ProgressPage />); await screen.findByText('Без баллов');
    expect([...container.querySelectorAll<HTMLElement>('.prog-lab-bar-track .prog-bar-fill')].map(e => e.style.width)).toEqual(['100%', '0%']);
});

it('shows the page skeleton in the final layout until both blocks answer', async () => {
    let release!: () => void;
    const gate = new Promise<void>(resolve => { release = resolve; });
    server.use(
        http.get(`${API}/public/api/v1/laboratories/progress/my`, async () => { await gate; return HttpResponse.json(progress); }),
        http.get(`${API}/public/api/v1/laboratories/progress/leaderboard`, async () => { await gate; return HttpResponse.json(leaderboard); }),
    );
    const { container } = renderPage(<ProgressPage />);
    expect(screen.getByRole('status', { name: 'Загрузка общего прогресса' })).toHaveAttribute('aria-busy', 'true');
    expect(screen.getByRole('status', { name: 'Загрузка прогресса по работам' })).toHaveAttribute('aria-busy', 'true');
    expect(screen.getByRole('status', { name: 'Загрузка рейтинга' })).toHaveAttribute('aria-busy', 'true');
    // Заглушки — в разметке итоговых строк: высота строк та же, что у ответа
    expect(container.querySelectorAll('[aria-busy="true"] .prog-lab-item')).toHaveLength(5);
    expect(container.querySelectorAll('[aria-busy="true"] .prog-leader-item')).toHaveLength(5);
    await act(async () => release());
    expect(await screen.findByText('50%')).toBeInTheDocument();
    expect(container.querySelector('[aria-busy="true"]')).not.toBeInTheDocument();
    expect(screen.queryByRole('status')).not.toBeInTheDocument();
});

it('keeps the leaderboard when progress fails and reloads only progress on retry', async () => {
    let progressCalls = 0; let leaderboardCalls = 0;
    server.use(
        http.get(`${API}/public/api/v1/laboratories/progress/my`, () => {
            progressCalls += 1;
            return progressCalls === 1
                ? HttpResponse.json({ code: 'server.internal_error', traceId: 'trace-prog' }, { status: 500 })
                : HttpResponse.json(progress);
        }),
        http.get(`${API}/public/api/v1/laboratories/progress/leaderboard`, () => { leaderboardCalls += 1; return HttpResponse.json(leaderboard); }),
    );
    renderPage(<ProgressPage />);
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Не удалось загрузить прогресс');
    expect(alert).toHaveTextContent('trace-prog');
    expect(await screen.findByText('Вы')).toBeInTheDocument();
    await userEvent.setup().click(within(alert).getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByText('50%')).toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect([progressCalls, leaderboardCalls]).toEqual([2, 1]);
});

it('retries the leaderboard from its own card', async () => {
    let calls = 0;
    server.use(
        http.get(`${API}/public/api/v1/laboratories/progress/my`, () => HttpResponse.json(progress)),
        http.get(`${API}/public/api/v1/laboratories/progress/leaderboard`, () => {
            calls += 1;
            return calls === 1 ? HttpResponse.json({ code: 'server.internal_error' }, { status: 500 }) : HttpResponse.json(leaderboard);
        }),
    );
    renderPage(<ProgressPage />);
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Не удалось загрузить рейтинг');
    expect(screen.getByText('50%')).toBeInTheDocument();
    await userEvent.setup().click(within(alert).getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByText('Вы')).toBeInTheDocument();
});

it('leads from a work in the progress list to its card', async () => {
    server.use(http.get(`${API}/public/api/v1/laboratories/progress/my`, () => HttpResponse.json(progress)),
        http.get(`${API}/public/api/v1/laboratories/progress/leaderboard`, () => HttpResponse.json(leaderboard)));
    renderPage(<ProgressPage />);
    await userEvent.setup().click(await screen.findByRole('link', { name: 'Сети' }));
    expect(screen.getByLabelText('Current route')).toHaveTextContent('/labs/lab-1');
});
