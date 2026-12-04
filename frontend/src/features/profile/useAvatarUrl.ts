import { useEffect, useRef, useState } from 'react';
import { fetchAvatarBlob } from './profileApi';

interface Loaded {
    key: string;
    url: string | null;
}

/**
 * objectURL аватара пользователя для `<img>`. Пока грузится новая версия, показывается прежняя;
 * прежний URL освобождается после замены и при размонтировании. null — показываем инициалы.
 */
export function useAvatarUrl(userId: string | undefined, version: string | null | undefined): string | null {
    const key = userId && version ? `${userId}:${version}` : null;
    const [loaded, setLoaded] = useState<Loaded | null>(null);
    const currentUrl = useRef<string | null>(null);

    useEffect(() => {
        if (!userId || !version || !key) return;
        const controller = new AbortController();
        fetchAvatarBlob(userId, version, controller.signal)
            .then(blob => {
                if (controller.signal.aborted) return;
                const canCreate = typeof URL.createObjectURL === 'function';
                const url = canCreate ? URL.createObjectURL(blob) : null;
                if (currentUrl.current && typeof URL.revokeObjectURL === 'function') URL.revokeObjectURL(currentUrl.current);
                currentUrl.current = url;
                setLoaded({ key, url });
            })
            .catch(() => {
                if (!controller.signal.aborted) setLoaded({ key, url: null });
            });
        return () => controller.abort();
    }, [key, userId, version]);

    useEffect(() => () => {
        if (currentUrl.current && typeof URL.revokeObjectURL === 'function') URL.revokeObjectURL(currentUrl.current);
        currentUrl.current = null;
    }, []);

    if (!key || !loaded) return null;
    // Новая версия ещё грузится — оставляем прежнюю картинку, без мигания инициалами
    return loaded.url;
}
