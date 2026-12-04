import { describe, expect, it } from 'vitest';
import { http, HttpResponse } from 'msw';
import axiosInstance from './axiosInstance';
import { noteServerDate, serverNow, serverOffsetMs } from './serverClock';
import { describeDeadline } from '../features/labs/labStatus';
import { API, server } from '../test/mocks/server';

describe('serverClock (С6)', () => {
    it('keeps the device clock when no server date was seen', () => {
        expect(serverOffsetMs()).toBe(0);
        expect(Math.abs(serverNow().getTime() - Date.now())).toBeLessThan(50);
    });

    it('takes the offset from the Date header and ignores sub-two-second drift', () => {
        const received = Date.UTC(2026, 11, 4, 10, 0, 0);
        noteServerDate('Fri, 04 Dec 2026 12:00:00 GMT', received);
        expect(serverOffsetMs()).toBe(2 * 3600_000);
        noteServerDate('Fri, 04 Dec 2026 10:00:01 GMT', received);
        expect(serverOffsetMs()).toBe(0);
    });

    it('ignores empty and unparsable headers', () => {
        noteServerDate('Fri, 04 Dec 2026 12:00:00 GMT', Date.UTC(2026, 11, 4, 10));
        noteServerDate('', Date.now());
        noteServerDate('not a date', Date.now());
        noteServerDate(undefined, Date.now());
        expect(serverOffsetMs()).toBe(2 * 3600_000);
    });

    it('learns the server time from any API response', async () => {
        const serverTime = new Date(Date.now() + 3 * 86_400_000);
        server.use(http.get(`${API}/test-clock`, () => HttpResponse.json({}, { headers: { Date: serverTime.toUTCString() } })));
        await axiosInstance.get('/test-clock');
        expect(Math.abs(serverNow().getTime() - serverTime.getTime())).toBeLessThan(2000);
    });

    it('decides "overdue" by the server clock even when the device clock is behind', () => {
        // Устройство отстаёт на 2 дня: по его часам до срока ещё сутки, по серверу срок прошёл вчера
        const deadline = new Date(Date.now() + 86_400_000).toISOString();
        expect(describeDeadline(deadline, 0)?.overdue).toBe(false);
        noteServerDate(new Date(Date.now() + 2 * 86_400_000).toUTCString());
        expect(describeDeadline(deadline, 0)?.overdue).toBe(true);
    });
});
