import { describe, expect, it } from 'vitest';
import { describeDeadline, labStatusMeta, plural } from './labStatus';

const now = new Date(2026, 11, 10, 12, 0);

describe('labStatus', () => {
    it('declines Russian nouns', () => {
        expect([1, 2, 5, 11, 21, 22, 25].map(n => plural(n, ['работа', 'работы', 'работ'])))
            .toEqual(['работа', 'работы', 'работ', 'работ', 'работа', 'работы', 'работ']);
    });

    it('names statuses the way the mobile list shows them', () => {
        expect(labStatusMeta(0)).toEqual({ label: 'Не начата', tone: 'muted' });
        expect(labStatusMeta(2).label).toBe('Отчёт на проверке');
        expect(labStatusMeta(3, true)).toEqual({ label: 'Флаг сдан', tone: 'success' });
        expect(labStatusMeta(3, false).label).toBe('Отчёт принят');
        expect(labStatusMeta(4)).toEqual({ label: 'Нужны правки', tone: 'warning' });
    });

    it('counts days left and highlights close and missed deadlines', () => {
        expect(describeDeadline(null, 0, now)).toBeNull();
        expect(describeDeadline('not a date', 0, now)).toBeNull();
        expect(describeDeadline(new Date(2026, 11, 20, 23, 59).toISOString(), 0, now))
            .toMatchObject({ label: 'до 20 дек. · осталось 11 дней', tone: 'muted', overdue: false });
        expect(describeDeadline(new Date(2026, 11, 12, 23, 59).toISOString(), 1, now))
            .toMatchObject({ label: 'до 12 дек. · осталось 3 дня', tone: 'warning' });
        expect(describeDeadline(new Date(2026, 11, 11, 11, 0).toISOString(), 4, now))
            .toMatchObject({ label: 'до 11 дек. · остался 1 день', tone: 'warning' });
        expect(describeDeadline(new Date(2026, 11, 10, 23, 59).toISOString(), 0, now))
            .toMatchObject({ label: 'сегодня до 23:59', tone: 'danger', overdue: false });
        expect(describeDeadline(new Date(2026, 11, 1).toISOString(), 0, now))
            .toMatchObject({ label: 'Срок прошёл 1 дек.', tone: 'danger', overdue: true });
        expect(describeDeadline(new Date(2027, 0, 15).toISOString(), 0, now)?.label).toMatch(/^до 15 янв\. 2027/);
    });

    it('only mentions the deadline once the work is submitted or done', () => {
        expect(describeDeadline(new Date(2026, 11, 1).toISOString(), 2, now))
            .toMatchObject({ label: 'до 1 дек.', tone: 'muted', overdue: false });
        expect(describeDeadline(new Date(2026, 11, 1).toISOString(), 3, now)?.overdue).toBe(false);
    });
});
