import { vi } from 'vitest';
import { PHONE_QUERY } from '../../hooks/useIsPhone';

/** Ширина и тип указателя для matchMedia в jsdom: телефон — узкий экран и сенсор. */
export function stubViewport({ phone, touch = phone }: { phone: boolean; touch?: boolean }) {
    vi.stubGlobal('matchMedia', (query: string) => ({
        matches: query === PHONE_QUERY ? phone : query === '(pointer: coarse)' ? touch : false,
        media: query,
        addEventListener: vi.fn(),
        removeEventListener: vi.fn(),
    }));
}

/** visualViewport с управляемой высотой: имитирует экранную клавиатуру iOS/Android. */
export function stubVisualViewport(height = window.innerHeight) {
    const viewport = Object.assign(new EventTarget(), { height, scale: 1 });
    vi.stubGlobal('visualViewport', viewport);
    return {
        resize(next: number) {
            viewport.height = next;
            viewport.dispatchEvent(new Event('resize'));
        },
    };
}
