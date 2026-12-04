import { useEffect, useState } from 'react';
import { subscribeConnection, type ConnectionState } from '../../utils/apiError';
import './ConnectionToast.css';

const CONNECTION_TOAST_TEXT = {
    lost: 'Нет связи с сервером. Проверьте интернет — мы продолжим, когда связь вернётся',
    slow: 'Сервер отвечает медленно. Если данные не обновились, нажмите «Повторить» на экране',
    close: 'Скрыть сообщение о связи',
} as const;

/**
 * Общий тост о сетевом сбое или таймауте любого запроса через axiosInstance.
 * Исчезает сам, как только следующий запрос прошёл или браузер снова в сети.
 * Повтор конкретного действия — на экране (ErrorBanner), здесь только состояние связи.
 */
export function ConnectionToast() {
    const [state, setState] = useState<ConnectionState>('restored');

    useEffect(() => {
        const unsubscribe = subscribeConnection(setState);
        const online = () => setState('restored');
        const offline = () => setState('lost');
        window.addEventListener('online', online);
        window.addEventListener('offline', offline);
        return () => {
            unsubscribe();
            window.removeEventListener('online', online);
            window.removeEventListener('offline', offline);
        };
    }, []);

    if (state === 'restored') return null;

    return (
        <div className="connection-toast" role="status" aria-live="polite">
            <span className="connection-toast__dot" aria-hidden="true" />
            <p className="connection-toast__text">{CONNECTION_TOAST_TEXT[state]}</p>
            <button
                type="button"
                className="connection-toast__close"
                aria-label={CONNECTION_TOAST_TEXT.close}
                onClick={() => setState('restored')}
            >
                ×
            </button>
        </div>
    );
}
