import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Link, useLocation } from 'react-router-dom';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { requestPasswordReset } from '../../features/auth/recoveryApi';
import { parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import { AccountShell } from './AccountShell';
import { looksLikeEmail, RECOVERY_ERROR_MESSAGES, RECOVERY_TEXT } from './recoveryText';

/** Переход сюда может передать адрес (например, «Запросить новую ссылку»), но только через state, не через URL. */
interface ForgotState {
    email?: string;
}

/** Запрос ссылки для смены пароля (макет стр. 26) и «Проверьте почту» (стр. 27). */
export default function ForgotPasswordPage() {
    const location = useLocation();
    const [email, setEmail] = useState(() => (location.state as ForgotState | null)?.email ?? '');
    const [fieldError, setFieldError] = useState('');
    const [error, setError] = useState<ApiErrorInfo | null>(null);
    const [sending, setSending] = useState(false);
    const [sentTo, setSentTo] = useState<string | null>(null);
    const headingRef = useRef<HTMLHeadingElement>(null);
    const inputRef = useRef<HTMLInputElement>(null);
    const abortRef = useRef<AbortController | null>(null);
    const firstRender = useRef(true);

    useEffect(() => () => abortRef.current?.abort(), []);

    // Смена экрана (форма ↔ «Проверьте почту») переносит фокус на заголовок, чтобы его прочитала программа экранного доступа
    useEffect(() => {
        if (firstRender.current) {
            firstRender.current = false;
            return;
        }
        if (sentTo) headingRef.current?.focus();
        else inputRef.current?.focus();
    }, [sentTo]);

    const submit = async (event?: FormEvent) => {
        event?.preventDefault();
        if (sending) return;
        const value = email.trim();
        const problem = !value ? RECOVERY_TEXT.emailRequired : !looksLikeEmail(value) ? RECOVERY_TEXT.emailInvalid : '';
        setFieldError(problem);
        setError(null);
        if (problem) {
            inputRef.current?.focus();
            return;
        }

        abortRef.current?.abort();
        const controller = new AbortController();
        abortRef.current = controller;
        setSending(true);
        try {
            await requestPasswordReset(value, controller.signal);
            setSentTo(value);
        } catch (requestError) {
            const info = parseApiError(requestError, { messages: RECOVERY_ERROR_MESSAGES, fallback: RECOVERY_TEXT.sendFailed });
            if (info.isCancelled) return;
            const emailError = info.fieldErrors.email?.[0];
            if (emailError) setFieldError(RECOVERY_TEXT.emailInvalid);
            else setError(info);
        } finally {
            if (abortRef.current === controller) setSending(false);
        }
    };

    if (sentTo) {
        return (
            <AccountShell>
                <h1 className="login-form__title recovery-title" tabIndex={-1} ref={headingRef}>{RECOVERY_TEXT.sentTitle}</h1>
                <p className="login-form__subtitle recovery-subtitle" role="status">{RECOVERY_TEXT.sentText(sentTo)}</p>
                <p className="recovery-note recovery-note--spaced">{RECOVERY_TEXT.sentHint}</p>
                <button type="button" className="submit-button" onClick={() => setSentTo(null)}>
                    {RECOVERY_TEXT.changeEmail}
                </button>
                <Link className="recovery-link" to="/login">{RECOVERY_TEXT.backToLogin}</Link>
            </AccountShell>
        );
    }

    return (
        <AccountShell>
            <form noValidate onSubmit={submit} aria-busy={sending}>
                <h1 className="login-form__title recovery-title" tabIndex={-1} ref={headingRef}>{RECOVERY_TEXT.forgotTitle}</h1>
                <p className="login-form__subtitle">{RECOVERY_TEXT.forgotSubtitle}</p>

                <div className="input-group recovery-field">
                    <label className="input-label" htmlFor="forgot-email">{RECOVERY_TEXT.emailLabel}</label>
                    <input
                        id="forgot-email"
                        ref={inputRef}
                        type="email"
                        inputMode="email"
                        autoComplete="email"
                        autoCapitalize="none"
                        spellCheck={false}
                        placeholder={RECOVERY_TEXT.emailPlaceholder}
                        value={email}
                        onChange={event => setEmail(event.target.value)}
                        className={`input-field${fieldError ? ' recovery-input--error' : ''}`}
                        aria-invalid={fieldError ? true : undefined}
                        aria-describedby={fieldError ? 'forgot-email-error' : undefined}
                        maxLength={255}
                        autoFocus
                    />
                    {fieldError && <p id="forgot-email-error" className="recovery-note recovery-note--error">{fieldError}</p>}
                </div>

                <ErrorBanner
                    className="recovery-banner"
                    error={error}
                    onRetry={error?.retryable && !error.retryAfterSeconds ? () => submit() : undefined}
                    retrying={sending}
                />

                <button type="submit" className="submit-button" disabled={sending}>
                    {sending ? RECOVERY_TEXT.sending : RECOVERY_TEXT.sendLink}
                </button>
                <Link className="recovery-link" to="/login">{RECOVERY_TEXT.backToLogin}</Link>
            </form>
        </AccountShell>
    );
}
