import { act, renderHook, waitFor } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { API, server } from '../test/mocks/server';
import { setSession } from '../test/helpers/session';
import { useApiResource } from './useApiResource';

describe('useApiResource', () => {
    it('is loading until the response arrives, then exposes the data', async () => {
        setSession();
        server.use(http.get(`${API}/public/items`, () => HttpResponse.json({ value: 1 })));
        const { result } = renderHook(() => useApiResource<{ value: number }>('/public/items', 'Не удалось'));
        expect(result.current.loading).toBe(true);
        await waitFor(() => expect(result.current.loading).toBe(false));
        expect(result.current.data).toEqual({ value: 1 });
        expect(result.current.error).toBeNull();
    });

    it('reports a parsed error with the screen fallback and loads again on reload', async () => {
        setSession();
        let calls = 0;
        server.use(http.get(`${API}/public/items`, () => {
            calls += 1;
            return calls === 1 ? new HttpResponse(null, { status: 500 }) : HttpResponse.json({ value: 2 });
        }));
        const { result } = renderHook(() => useApiResource<{ value: number }>('/public/items', 'Не удалось загрузить'));
        await waitFor(() => expect(result.current.error?.message).toBe('Не удалось загрузить'));
        act(() => result.current.reload());
        expect(result.current.loading).toBe(true);
        expect(result.current.error).toBeNull();
        await waitFor(() => expect(result.current.data).toEqual({ value: 2 }));
        expect(calls).toBe(2);
    });

    it('lets the latest address win when the address changes mid-request', async () => {
        setSession();
        let releaseSlow!: () => void;
        const slow = new Promise<void>(resolve => { releaseSlow = resolve; });
        server.use(
            http.get(`${API}/public/slow`, async () => { await slow; return HttpResponse.json('slow'); }),
            http.get(`${API}/public/fast`, () => HttpResponse.json('fast')),
        );
        const { result, rerender } = renderHook(({ url }) => useApiResource<string>(url, 'x'), { initialProps: { url: '/public/slow' } });
        rerender({ url: '/public/fast' });
        await waitFor(() => expect(result.current.data).toBe('fast'));
        await act(async () => releaseSlow());
        expect(result.current.data).toBe('fast');
        expect(result.current.loading).toBe(false);
    });

    it('does not request anything without an address', () => {
        const { result } = renderHook(() => useApiResource<string>(null, 'x'));
        expect(result.current.loading).toBe(false);
        expect(result.current.data).toBeUndefined();
    });
});
