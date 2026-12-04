import { useEffect, useState } from 'react';

/** Телефонная ширина: нижняя навигация студента и мобильные раскладки экранов лабораторных (CB-23). */
export const PHONE_QUERY = '(max-width: 767.98px)';

const matches = (query: string): boolean =>
    typeof window !== 'undefined' && typeof window.matchMedia === 'function' && window.matchMedia(query).matches;

/** Совпадает ли media query сейчас; обновляется при повороте и изменении окна. Без matchMedia — false (десктоп). */
export function useMediaQuery(query: string): boolean {
    const [value, setValue] = useState(() => matches(query));

    useEffect(() => {
        if (typeof window.matchMedia !== 'function') return;
        const list = window.matchMedia(query);
        const update = () => setValue(list.matches);
        update();
        list.addEventListener('change', update);
        return () => list.removeEventListener('change', update);
    }, [query]);

    return value;
}

export const useIsPhone = (): boolean => useMediaQuery(PHONE_QUERY);
