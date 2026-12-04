import { afterEach, expect, it, vi } from 'vitest';
import { formatCountdown, lockFromSeconds } from './flagAttempts';

afterEach(() => vi.useRealTimers());

it.each([[0, '0:00'], [9, '0:09'], [65, '1:05'], [900, '15:00'], [3700, '1:01:40'], [-5, '0:00']])(
    'formats %i seconds as %s', (seconds, text) => expect(formatCountdown(seconds)).toBe(text));

it('anchors the lock to an absolute deadline and ignores empty retry values', () => {
    vi.useFakeTimers({ toFake: ['Date'] }); vi.setSystemTime(new Date('2026-11-30T12:00:00Z'));
    expect(lockFromSeconds(90)).toEqual({ deadline: Date.parse('2026-11-30T12:01:30Z'), seconds: 90 });
    expect(lockFromSeconds(null)).toBeNull(); expect(lockFromSeconds(0)).toBeNull(); expect(lockFromSeconds(undefined)).toBeNull();
});
