import type { ApiErrorInfo } from '../../utils/apiError';
import './ErrorBanner.css';

const ERROR_BANNER_TEXT = {
    retry: 'Повторить',
    retrying: 'Повторяем…',
    trace: 'Код обращения',
} as const;

interface ErrorBannerProps {
    /** Текст или разобранная ошибка API. */
    error: string | Pick<ApiErrorInfo, 'message' | 'traceId'> | null | undefined;
    /** Действие «Повторить»; кнопки нет, если не передано. */
    onRetry?: () => void;
    retryLabel?: string;
    /** Повтор уже идёт — кнопка заблокирована. */
    retrying?: boolean;
    className?: string;
}

/**
 * Сообщение об ошибке в контексте экрана: что случилось, что делать (кнопка «Повторить»)
 * и код обращения для поддержки. Объявляется вспомогательным технологиям сразу (role="alert").
 */
export function ErrorBanner({ error, onRetry, retryLabel = ERROR_BANNER_TEXT.retry, retrying = false, className }: ErrorBannerProps) {
    if (!error) return null;
    const message = typeof error === 'string' ? error : error.message;
    const traceId = typeof error === 'string' ? null : error.traceId;

    return (
        <div className={['error-banner', className].filter(Boolean).join(' ')} role="alert">
            <div className="error-banner__body">
                <p className="error-banner__message">{message}</p>
                {traceId && (
                    <p className="error-banner__trace">
                        {ERROR_BANNER_TEXT.trace}: <span className="error-banner__trace-id">{traceId}</span>
                    </p>
                )}
            </div>
            {onRetry && (
                <button type="button" className="error-banner__retry" onClick={onRetry} disabled={retrying}>
                    {retrying ? ERROR_BANNER_TEXT.retrying : retryLabel}
                </button>
            )}
        </div>
    );
}
