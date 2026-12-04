import { describe, expect, it } from 'vitest';
import { formatElapsed, formatTimeAgo } from './relativeTime';

const now = new Date('2026-12-04T12:00:00Z');
const before = (ms: number) => new Date(now.getTime() - ms).toISOString();
const MIN = 60 * 1000;

describe('formatTimeAgo', () => {
    it('rounds down to whole minutes, hours and days with Russian plural forms', () => {
        expect(formatTimeAgo(before(20 * 1000), now)).toBe('только что');
        expect(formatTimeAgo(before(1 * MIN), now)).toBe('1 минуту назад');
        expect(formatTimeAgo(before(3 * MIN), now)).toBe('3 минуты назад');
        expect(formatTimeAgo(before(6 * MIN), now)).toBe('6 минут назад');
        expect(formatTimeAgo(before(21 * MIN), now)).toBe('21 минуту назад');
        expect(formatTimeAgo(before(59 * MIN + 59 * 1000), now)).toBe('59 минут назад');
        expect(formatTimeAgo(before(60 * MIN), now)).toBe('1 час назад');
        expect(formatTimeAgo(before(119 * MIN), now)).toBe('1 час назад');
        expect(formatTimeAgo(before(3 * 60 * MIN), now)).toBe('3 часа назад');
        expect(formatTimeAgo(before(23 * 60 * MIN), now)).toBe('23 часа назад');
        expect(formatTimeAgo(before(24 * 60 * MIN), now)).toBe('1 день назад');
        expect(formatTimeAgo(before(6 * 24 * 60 * MIN), now)).toBe('6 дней назад');
        expect(formatTimeAgo(before(22 * 24 * 60 * MIN), now)).toBe('22 дня назад');
    });

    it('treats a slightly future time as now and an unknown date as a dash', () => {
        expect(formatTimeAgo(new Date(now.getTime() + 5000).toISOString(), now)).toBe('только что');
        expect(formatTimeAgo('not a date', now)).toBe('—');
        expect(formatElapsed('not a date', now)).toBeNull();
        expect(formatElapsed(before(6 * MIN), now)).toBe('6 минут');
    });
});
