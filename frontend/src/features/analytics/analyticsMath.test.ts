import { describe, expect, it } from 'vitest';
import {
    dayToIso, formatPercent, hasWeeklyActivity, isoToDay, isProblemLaboratory, plural,
    presetPeriod, rangeLabel, todayIso, validatePeriod, valueScale,
} from './analyticsMath';
import type { GroupAnalytics, LaboratoryAnalytics } from './analyticsApi';

const lab = (overrides: Partial<LaboratoryAnalytics> = {}): LaboratoryAnalytics => ({
    laboratoryId: 'lab', title: 'Работа', block: 'Блок', maxPoints: 10, hasFlag: true, deadlineAtUtc: null,
    acceptedCount: 0, submittedCount: 0, completionPercent: 80, averagePoints: null, revisionRequiredCount: 0,
    revisionRoundCount: 0, flagAttemptCount: 0, averageFlagAttempts: null, flagSolvedCount: 0, hintOpenCount: 0,
    hintStudentCount: 0, ...overrides,
});

describe('dates', () => {
    it('parses ISO days strictly without Date.parse', () => {
        expect(isoToDay('2024-02-29')).not.toBeNull();
        expect(isoToDay('2026-02-29')).toBeNull();
        expect(isoToDay('2026-13-01')).toBeNull();
        expect(isoToDay('30.11.2026')).toBeNull();
        expect(dayToIso(isoToDay('2026-11-30')!)).toBe('2026-11-30');
    });

    it('uses the local calendar day for today', () => {
        expect(todayIso(new Date(2026, 0, 5, 23, 59))).toBe('2026-01-05');
    });

    it('builds presets ending today inclusive', () => {
        expect(presetPeriod(12, '2026-11-30')).toEqual({ from: '2026-09-08', to: '2026-11-30' });
        expect(presetPeriod(4, '2026-03-01')).toEqual({ from: '2026-02-02', to: '2026-03-01' });
    });

    it('validates the period like the server', () => {
        expect(validatePeriod('2026-11-30', '2026-11-30')).toBeNull();
        expect(validatePeriod('2025-11-25', '2026-11-30')).toBeNull();
        expect(validatePeriod('2025-11-24', '2026-11-30')).toEqual({ field: 'from', message: 'Период — не длиннее 53 недель' });
        expect(validatePeriod('2026-12-01', '2026-11-30')?.message).toBe('Начало позже конца периода');
        expect(validatePeriod('', '2026-11-30')?.field).toBe('from');
        expect(validatePeriod('2026-11-01', '')?.field).toBe('to');
    });
});

describe('chart scales', () => {
    it('builds a readable integer axis that covers the maximum', () => {
        expect(valueScale(0)).toEqual({ max: 1, ticks: [0, 1] });
        expect(valueScale(3)).toEqual({ max: 3, ticks: [0, 1, 2, 3] });
        expect(valueScale(8)).toEqual({ max: 8, ticks: [0, 2, 4, 6, 8] });
        expect(valueScale(10)).toEqual({ max: 10, ticks: [0, 5, 10] });
        expect(valueScale(23)).toEqual({ max: 30, ticks: [0, 10, 20, 30] });
        expect(valueScale(120)).toEqual({ max: 150, ticks: [0, 50, 100, 150] });
    });

    it('labels score buckets', () => {
        expect(rangeLabel({ from: 6, to: 11, studentCount: 2 })).toBe('6–11');
        expect(rangeLabel({ from: 0, to: 0, studentCount: 2 })).toBe('0');
    });
});

describe('formulas', () => {
    it('flags a laboratory with low completion or many flag attempts', () => {
        expect(isProblemLaboratory(lab({ completionPercent: 49.9 }))).toBe(true);
        expect(isProblemLaboratory(lab({ completionPercent: 50 }))).toBe(false);
        expect(isProblemLaboratory(lab({ averageFlagAttempts: 5 }))).toBe(true);
        expect(isProblemLaboratory(lab({ completionPercent: null }))).toBe(false);
    });

    it('detects an empty period', () => {
        const base = { weekly: [{ weekStart: '2026-11-02', submitted: 0, accepted: 0, revisionRequested: 0, flagsSolved: 0 }] } as GroupAnalytics;
        expect(hasWeeklyActivity(base)).toBe(false);
        expect(hasWeeklyActivity({ ...base, weekly: [{ ...base.weekly[0], flagsSolved: 1 }] })).toBe(true);
    });

    it('formats numbers for ru-RU and declines nouns', () => {
        expect(formatPercent(26.5)).toBe('26,5%');
        expect(plural(1, ['студент', 'студента', 'студентов'])).toBe('студент');
        expect(plural(3, ['студент', 'студента', 'студентов'])).toBe('студента');
        expect(plural(11, ['студент', 'студента', 'студентов'])).toBe('студентов');
        expect(plural(25, ['студент', 'студента', 'студентов'])).toBe('студентов');
    });
});
