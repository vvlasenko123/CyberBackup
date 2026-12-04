import { describe, expect, it } from 'vitest';
import { buildNextSteps, daysUntil, greeting, nextTitle, upcomingDeadlines, weekDeadlines } from './nextSteps';

const now = new Date(2026, 11, 4, 19, 0);
const at = (day: number, hour = 23) => new Date(2026, 11, day, hour, 59).toISOString();
const lab = (id: string, extra: object = {}) => ({ id, title: id, status: 0 as const, maxPoints: 100, ...extra });

describe('buildNextSteps', () => {
    it('orders revisions, overdue, soon deadlines and fresh answers, skipping settled and distant works', () => {
        const steps = buildNextSteps([
            lab('soon', { deadlineAtUtc: at(6) }),
            lab('far', { deadlineAtUtc: at(20) }),
            lab('late', { deadlineAtUtc: at(1), status: 1 }),
            lab('fix', { status: 4 }),
            lab('review', { status: 2, deadlineAtUtc: at(5) }),
            lab('today', { deadlineAtUtc: at(4) }),
        ], [
            { id: 'old', status: 1, createdAtUtc: at(1, 10) },
            { id: 'new', status: 1, createdAtUtc: at(3, 10) },
            { id: 'open', status: 0, createdAtUtc: at(3, 10) },
        ], [], now);
        expect(steps.map(step => step.key)).toEqual(['revision-fix', 'overdue-late', 'deadline-today', 'deadline-soon', 'answer-new', 'answer-old']);
        expect(steps[2].badge).toBe('Срок сегодня');
        expect(steps[3].badge).toBe('Срок через 2 дня');
        expect(steps[0].detail).toMatch(/Преподаватель вернул отчёт/);
    });

    it('counts calendar days and builds titles and greetings', () => {
        expect(daysUntil(at(5, 1), now)).toBe(1);
        expect(daysUntil(at(3), now)).toBe(-1);
        expect(nextTitle(1)).toBe('Дальше: 1 дело');
        expect(nextTitle(5)).toBe('Дальше: 5 дел');
        expect(greeting(now, 'Куст Глеб')).toBe('Добрый вечер, Глеб');
        expect(greeting(new Date(2026, 11, 4, 9), 'Глеб')).toBe('Доброе утро, Глеб');
        expect(greeting(new Date(2026, 11, 4, 2), null)).toBe('Доброй ночи');
    });

    it('lists upcoming deadlines and the teacher week', () => {
        expect(upcomingDeadlines([lab('a', { deadlineAtUtc: at(20) }), lab('b', { deadlineAtUtc: at(6) }), lab('c', { deadlineAtUtc: at(1) })], now)
            .map(item => [item.id, item.days])).toEqual([['b', 2], ['a', 16]]);
        expect(weekDeadlines([
            { id: 'x', title: 'x', deadlineAtUtc: at(10) },
            { id: 'y', title: 'y', deadlineAtUtc: at(12) },
            { id: 'draft', title: 'draft', deadlineAtUtc: at(6), isPublished: false },
        ], now).map(item => item.id)).toEqual(['x']);
    });
});
