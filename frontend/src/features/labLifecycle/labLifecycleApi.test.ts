import { describe, expect, it } from 'vitest';
import { http, HttpResponse } from 'msw';
import { API, server } from '../../test/mocks/server';
import { setSession } from '../../test/helpers/session';
import { parseApiError } from '../../utils/apiError';
import {
    type CopySettings, FLAG_SECRET, archiveLaboratory, bulkCopyLaboratories, copyLaboratory, deleteLaboratory, newIdempotencyKey, unarchiveLaboratory,
} from './labLifecycleApi';

const BASE = `${API}/public/api/v1/teacher/laboratories`;
const settings: CopySettings = { groupIds: ['g1'], shiftDays: 180, publish: false, flagSecret: FLAG_SECRET.regenerate };

describe('labLifecycleApi', () => {
    it('sends the copy with its idempotency key and returns the new work', async () => {
        setSession('teacher');
        let key: string | null = null; let body: unknown;
        server.use(http.post(`${BASE}/lab-1/copy`, async ({ request }) => {
            key = request.headers.get('Idempotency-Key'); body = await request.json();
            return HttpResponse.json({ id: 'copy-1', sourceLaboratoryId: 'lab-1', title: 'Сети (2027)', isPublished: false, deadlineAtUtc: null });
        }));
        const result = await copyLaboratory('lab-1', { ...settings, title: 'Сети (2027)' }, 'key-1');
        expect(result.id).toBe('copy-1');
        expect(key).toBe('key-1');
        expect(body).toEqual({ groupIds: ['g1'], shiftDays: 180, publish: false, flagSecret: 0, title: 'Сети (2027)' });
    });

    it('returns the bulk report as is', async () => {
        setSession('teacher');
        server.use(http.post(`${BASE}/copy`, () => HttpResponse.json({ copied: 1, failed: 1, isPublished: true, items: [] })));
        expect(await bulkCopyLaboratories({ ...settings, laboratoryIds: ['a', 'b'] }, 'key-2')).toMatchObject({ copied: 1, failed: 1 });
    });

    it('archives, restores and deletes through the teacher routes', async () => {
        setSession('teacher');
        server.use(
            http.post(`${BASE}/lab-1/archive`, () => HttpResponse.json({ id: 'lab-1', isArchived: true, archivedAtUtc: '2026-12-01T00:00:00Z' })),
            http.post(`${BASE}/lab-1/unarchive`, () => HttpResponse.json({ id: 'lab-1', isArchived: false, archivedAtUtc: null })),
            http.delete(`${BASE}/lab-1`, () => HttpResponse.json({ result: 'archived', archivedAtUtc: '2026-12-01T00:00:00Z' })),
        );
        expect((await archiveLaboratory('lab-1')).isArchived).toBe(true);
        expect((await unarchiveLaboratory('lab-1')).isArchived).toBe(false);
        expect((await deleteLaboratory('lab-1')).result).toBe('archived');
    });

    it('maps server error codes to human messages', async () => {
        setSession('teacher');
        server.use(http.post(`${BASE}/lab-1/copy`, () => HttpResponse.json(
            { code: 'request.idempotency_key_reused', message: 'raw', traceId: 't-1' }, { status: 409 })));
        const error = await copyLaboratory('lab-1', settings, 'key-3').then(() => null, parseApiError);
        if (!error) throw new Error('copy must fail');
        expect(error).toMatchObject({ status: 409, code: 'request.idempotency_key_reused', traceId: 't-1' });
        expect(error.message).toMatch(/уже выполнялась/);
    });

    it('creates keys the server accepts with and without randomUUID', () => {
        const pattern = /^[A-Za-z0-9-]{1,64}$/;
        expect(newIdempotencyKey()).toMatch(pattern);
        const own = Object.getOwnPropertyDescriptor(crypto, 'randomUUID');
        Object.defineProperty(crypto, 'randomUUID', { value: undefined, configurable: true, writable: true });
        try {
            const key = newIdempotencyKey();
            expect(key).toMatch(/^[0-9a-f]{32}$/);
            expect(key).not.toBe(newIdempotencyKey());
        } finally {
            if (own) Object.defineProperty(crypto, 'randomUUID', own);
            else delete (crypto as { randomUUID?: unknown }).randomUUID;
        }
        expect(typeof crypto.randomUUID).toBe('function');
    });
});
