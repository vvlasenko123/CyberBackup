import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { isLinkErrorCode, readLinkToken, resetPassword, validateResetToken, type LinkErrorCode } from '../../features/auth/recoveryApi';
import { clearSession } from '../../features/auth/session';
import { parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import { AccountShell } from './AccountShell';
import { MessageScreen } from './LinkProblem';
import { PasswordField } from './PasswordField';
import { RecoveryFormSkeleton } from './RecoveryPageFallback';
import { formatLinkTime, passwordProblem, RECOVERY_ERROR_MESSAGES, RECOVERY_TEXT, RESET_LINK_PROBLEMS } from './recoveryText';

type Stage =
    | { kind: 'checking' }
    | { kind: 'form'; expiresAt: string | null }
    | { kind: 'link'; code: LinkErrorCode }
    | { kind: 'failed'; error: ApiErrorInfo }
    | { kind: 'done' };

interface ResetState {
    token?: string;
}

/** Новый пароль по ссылке из письма (стр. 33), «Ссылка устарела» (стр. 32), «Пароль изменён» (стр. 34). */
function ResetPasswordFlow() {
    const location = useLocation();
    const navigate = useNavigate();
    // Токен из ссылки убирается из адресной строки; на случай перезагрузки остаётся в state записи истории
    const [token] = useState(() =>
        readLinkToken(location.hash, location.search) ?? (location.state as ResetState | null)?.token ?? null);
    const [stage, setStage] = useState<Stage>(() =>
        token ? { kind: 'checking' } : { kind: 'link', code: 'auth.link_invalid' });
    const [password, setPassword] = useState('');
    const [repeat, setRepeat] = useState('');
    const [touched, setTouched] = useState(false);
    const [serverFieldError, setServerFieldError] = useState('');
    const [submitError, setSubmitError] = useState<ApiErrorInfo | null>(null);
    const [saving, setSaving] = useState(false);
    const headingRef = useRef<HTMLHeadingElement>(null);
    const abortRef = useRef<AbortController | null>(null);

    useEffect(() => {
        if (token && (location.hash || location.search)) {
            navigate({ pathname: location.pathname }, { replace: true, state: { token } satisfies ResetState });
        }
    }, [token, location.hash, location.search, location.pathname, navigate]);

    const [attempt, setAttempt] = useState(0);

    useEffect(() => {
        if (!token) return;
        const controller = new AbortController();
        validateResetToken(token, controller.signal)
            .then(({ expiresAt }) => setStage({ kind: 'form', expiresAt }))
            .catch(error => {
                const info = parseApiError(error, { messages: RECOVERY_ERROR_MESSAGES, fallback: RECOVERY_TEXT.validateFailed });
                if (info.isCancelled) return;
                setStage(isLinkErrorCode(info.code) ? { kind: 'link', code: info.code } : { kind: 'failed', error: info });
            });
        return () => controller.abort();
    }, [token, attempt]);

    useEffect(() => () => abortRef.current?.abort(), []);

    // Итоговые экраны получают фокус на заголовке: программа экранного доступа сразу прочитает результат
    useEffect(() => {
        if (stage.kind === 'link' || stage.kind === 'done') headingRef.current?.focus();
    }, [stage.kind]);

    const passwordError = touched ? passwordProblem(password) ?? undefined : undefined;
    const repeatError = touched
        ? (!repeat ? RECOVERY_TEXT.repeatRequired : repeat !== password ? RECOVERY_TEXT.passwordsDiffer : undefined)
        : undefined;

    const submit = async (event?: FormEvent) => {
        event?.preventDefault();
        if (saving || !token) return;
        setTouched(true);
        setServerFieldError('');
        setSubmitError(null);
        if (passwordProblem(password) || !repeat || repeat !== password) return;

        abortRef.current?.abort();
        const controller = new AbortController();
        abortRef.current = controller;
        setSaving(true);
        try {
            await resetPassword(token, password, controller.signal);
            // Сервер завершил все сессии; локальную тоже убираем, чтобы вход шёл с новым паролем
            clearSession();
            navigate(location.pathname, { replace: true, state: null });
            setStage({ kind: 'done' });
        } catch (error) {
            const info = parseApiError(error, { messages: RECOVERY_ERROR_MESSAGES, fallback: RECOVERY_TEXT.saveFailed });
            if (info.isCancelled) return;
            if (isLinkErrorCode(info.code)) setStage({ kind: 'link', code: info.code });
            else if (info.code === 'password.invalid' || info.fieldErrors.newPassword) {
                setServerFieldError(info.fieldErrors.newPassword?.[0] ?? info.message);
            } else setSubmitError(info);
        } finally {
            if (abortRef.current === controller) setSaving(false);
        }
    };

    let content;
    switch (stage.kind) {
        case 'checking':
            content = <RecoveryFormSkeleton fields={2} label={RECOVERY_TEXT.loading} />;
            break;
        case 'failed':
            content = (
                <MessageScreen title={RECOVERY_TEXT.resetTitle} text={RECOVERY_TEXT.resetSubtitle}>
                    <ErrorBanner
                        className="recovery-banner"
                        error={stage.error}
                        onRetry={() => {
                            setStage({ kind: 'checking' });
                            setAttempt(current => current + 1);
                        }}
                    />
                    <Link className="recovery-link" to="/login">{RECOVERY_TEXT.backToLogin}</Link>
                </MessageScreen>
            );
            break;
        case 'link': {
            const problem = RESET_LINK_PROBLEMS[stage.code];
            content = (
                <MessageScreen title={problem.title} text={problem.text} headingRef={headingRef}>
                    <Link className="submit-button recovery-button-link" to="/forgot-password">{RECOVERY_TEXT.requestNewLink}</Link>
                    <Link className="recovery-link" to="/login">{RECOVERY_TEXT.backToLogin}</Link>
                </MessageScreen>
            );
            break;
        }
        case 'done':
            content = (
                <MessageScreen title={RECOVERY_TEXT.doneTitle} text={RECOVERY_TEXT.doneText} headingRef={headingRef} live>
                    <Link className="submit-button recovery-button-link" to="/login" replace>{RECOVERY_TEXT.signIn}</Link>
                </MessageScreen>
            );
            break;
        case 'form':
            content = (
                <form noValidate onSubmit={submit} aria-busy={saving}>
                    <h1 className="login-form__title recovery-title">{RECOVERY_TEXT.resetTitle}</h1>
                    <p className="login-form__subtitle">{RECOVERY_TEXT.resetSubtitle}</p>
                    <PasswordField
                        id="reset-password"
                        label={RECOVERY_TEXT.newPassword}
                        value={password}
                        onChange={setPassword}
                        hint={RECOVERY_TEXT.passwordHint}
                        error={serverFieldError || passwordError}
                        autoFocus
                    />
                    <PasswordField
                        id="reset-password-repeat"
                        label={RECOVERY_TEXT.repeatPassword}
                        value={repeat}
                        onChange={setRepeat}
                        error={repeatError}
                    />
                    {stage.expiresAt && (
                        <p className="recovery-note">{RECOVERY_TEXT.expiresAt(formatLinkTime(stage.expiresAt))}</p>
                    )}
                    <ErrorBanner
                        className="recovery-banner"
                        error={submitError}
                        onRetry={submitError?.retryable && !submitError.retryAfterSeconds ? () => submit() : undefined}
                        retrying={saving}
                    />
                    <button type="submit" className="submit-button" disabled={saving}>
                        {saving ? RECOVERY_TEXT.saving : RECOVERY_TEXT.savePassword}
                    </button>
                </form>
            );
            break;
    }

    return <AccountShell>{content}</AccountShell>;
}

/**
 * Новая ссылка из письма, открытая в той же вкладке (меняется только #token), запускает экран заново:
 * ключ — токен из адреса, а после того как экран убрал токен из адреса, ключ сохраняется
 */
export default function ResetPasswordPage() {
    const location = useLocation();
    const linkToken = readLinkToken(location.hash, location.search);
    const [flowKey, setFlowKey] = useState(linkToken ?? 'no-link');
    if (linkToken && linkToken !== flowKey) setFlowKey(linkToken);
    return <ResetPasswordFlow key={flowKey} />;
}
