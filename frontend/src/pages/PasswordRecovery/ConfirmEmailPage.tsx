import { useEffect, useRef, useState } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { confirmEmail, isLinkErrorCode, readLinkToken, resendEmailConfirmation, type LinkErrorCode } from '../../features/auth/recoveryApi';
import { parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import { AccountShell } from './AccountShell';
import { MessageScreen } from './LinkProblem';
import { RecoveryFormSkeleton } from './RecoveryPageFallback';
import { CONFIRM_LINK_PROBLEMS, RECOVERY_ERROR_MESSAGES, RECOVERY_TEXT } from './recoveryText';

type Stage =
    | { kind: 'confirming' }
    | { kind: 'confirmed' }
    | { kind: 'link'; code: LinkErrorCode }
    | { kind: 'failed'; error: ApiErrorInfo }
    | { kind: 'prompt' };

const hasSession = () => Boolean(localStorage.getItem('token'));

/** Подтверждение адреса по ссылке из письма и повторная отправка письма (по образцу экранов стр. 32–34). */
function ConfirmEmailFlow() {
    const location = useLocation();
    const navigate = useNavigate();
    const [token] = useState(() => readLinkToken(location.hash, location.search));
    const [stage, setStage] = useState<Stage>(() => token ? { kind: 'confirming' } : { kind: 'prompt' });
    const [resendState, setResendState] = useState<'idle' | 'sending' | 'sent' | 'already'>('idle');
    const [resendError, setResendError] = useState<ApiErrorInfo | null>(null);
    const headingRef = useRef<HTMLHeadingElement>(null);
    const loggedIn = hasSession();

    // Ссылка одноразовая: после чтения токен убирается из адресной строки и истории
    useEffect(() => {
        if (token && (location.hash || location.search)) navigate({ pathname: location.pathname }, { replace: true });
    }, [token, location.hash, location.search, location.pathname, navigate]);

    const [attempt, setAttempt] = useState(0);

    const startedAttempt = useRef(-1);

    // Подтверждение гасит ссылку на сервере, поэтому запрос не отменяется и не повторяется при повторном запуске
    // эффекта (StrictMode): отмена fetch не отменила бы погашение, и второй запрос получил бы «ссылка использована»
    useEffect(() => {
        if (!token || startedAttempt.current === attempt) return;
        startedAttempt.current = attempt;
        confirmEmail(token)
            .then(() => setStage({ kind: 'confirmed' }))
            .catch(error => {
                const info = parseApiError(error, { messages: RECOVERY_ERROR_MESSAGES, fallback: RECOVERY_TEXT.confirmFailed });
                setStage(isLinkErrorCode(info.code) ? { kind: 'link', code: info.code } : { kind: 'failed', error: info });
            });
    }, [token, attempt]);

    useEffect(() => {
        if (stage.kind !== 'confirming') headingRef.current?.focus();
    }, [stage.kind]);

    const resend = async () => {
        if (resendState === 'sending') return;
        setResendError(null);
        setResendState('sending');
        try {
            await resendEmailConfirmation();
            setResendState('sent');
        } catch (error) {
            const info = parseApiError(error, { messages: RECOVERY_ERROR_MESSAGES, fallback: RECOVERY_TEXT.resendFailed });
            if (info.code === 'auth.email_already_confirmed') {
                setResendState('already');
                return;
            }
            setResendState('idle');
            if (!info.isCancelled) setResendError(info);
        }
    };

    const resendBlock = loggedIn ? (
        <>
            {resendState === 'sent' && <p className="recovery-note recovery-note--ok" role="status">{RECOVERY_TEXT.resent}</p>}
            {resendState === 'already' && <p className="recovery-note recovery-note--ok" role="status">{RECOVERY_TEXT.alreadyConfirmed}</p>}
            <ErrorBanner className="recovery-banner" error={resendError} />
            {resendState === 'already' || resendState === 'sent' ? (
                <Link className="submit-button recovery-button-link" to="/dashboard">{RECOVERY_TEXT.toDashboard}</Link>
            ) : (
                <button type="button" className="submit-button" onClick={resend} disabled={resendState === 'sending'}>
                    {resendState === 'sending' ? RECOVERY_TEXT.resending : RECOVERY_TEXT.resend}
                </button>
            )}
        </>
    ) : (
        <>
            <p className="recovery-note recovery-note--spaced">{RECOVERY_TEXT.confirmLoginText}</p>
            <Link className="submit-button recovery-button-link" to={`/login?next=${encodeURIComponent('/confirm-email')}`}>
                {RECOVERY_TEXT.signIn}
            </Link>
        </>
    );

    let content;
    switch (stage.kind) {
        case 'confirming':
            content = <RecoveryFormSkeleton fields={0} label={RECOVERY_TEXT.confirming} />;
            break;
        case 'confirmed':
            content = (
                <MessageScreen title={RECOVERY_TEXT.confirmedTitle} text={RECOVERY_TEXT.confirmedText} headingRef={headingRef} live>
                    <Link className="submit-button recovery-button-link" to={loggedIn ? '/dashboard' : '/login'}>
                        {loggedIn ? RECOVERY_TEXT.toDashboard : RECOVERY_TEXT.signIn}
                    </Link>
                </MessageScreen>
            );
            break;
        case 'failed':
            content = (
                <MessageScreen title={RECOVERY_TEXT.confirmTitle} text={RECOVERY_TEXT.confirmFailed} headingRef={headingRef}>
                    <ErrorBanner className="recovery-banner" error={stage.error}
                        onRetry={() => {
                            setStage({ kind: 'confirming' });
                            setAttempt(current => current + 1);
                        }} />
                </MessageScreen>
            );
            break;
        case 'link':
            content = (
                <MessageScreen title={CONFIRM_LINK_PROBLEMS[stage.code].title} text={CONFIRM_LINK_PROBLEMS[stage.code].text} headingRef={headingRef}>
                    {resendBlock}
                </MessageScreen>
            );
            break;
        case 'prompt':
            content = (
                <MessageScreen title={RECOVERY_TEXT.confirmPromptTitle} text={RECOVERY_TEXT.confirmPromptText} headingRef={headingRef}>
                    {resendBlock}
                </MessageScreen>
            );
            break;
    }

    return <AccountShell>{content}</AccountShell>;
}

/**
 * Новая ссылка из письма, открытая в той же вкладке (меняется только #token), запускает экран заново:
 * ключ — токен из адреса, а после того как экран убрал токен из адреса, ключ сохраняется
 */
export default function ConfirmEmailPage() {
    const location = useLocation();
    const linkToken = readLinkToken(location.hash, location.search);
    const [flowKey, setFlowKey] = useState(linkToken ?? 'no-link');
    if (linkToken && linkToken !== flowKey) setFlowKey(linkToken);
    return <ConfirmEmailFlow key={flowKey} />;
}
