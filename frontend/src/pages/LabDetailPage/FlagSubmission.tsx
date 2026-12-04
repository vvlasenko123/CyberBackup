import { useEffect, useId, useRef, useState } from 'react';
import type { FormEvent } from 'react';
import { isAxiosError } from 'axios';
import axiosInstance from '../../utils/axiosInstance';
import { Icon } from '../../components/Icon';
import { formatCountdown, lockFromSeconds } from './flagAttempts';
import type { FlagAttempts, FlagLock } from './flagAttempts';

type SubmitFlagResponse = {
    isCorrect: boolean;
    message: string;
    earnedPoints: number;
    status: string;
    remainingAttempts?: number | null;
    retryAfterSeconds?: number | null;
};

type ApiErrorBody = { code?: string; message?: string; retryAfterSeconds?: number };

const TEXT = {
    label: 'Флаг',
    placeholder: 'Введите флаг...',
    submit: 'Сдать флаг',
    submitting: 'Отправка...',
    wrong: 'Неверный флаг',
    network: 'Не удалось отправить флаг. Проверьте подключение и попробуйте ещё раз',
    server: 'Сервер не ответил. Попробуйте ещё раз через минуту',
    accepted: 'Флаг принят',
    lockedTitle: 'Попытки закончились',
    lockedBefore: 'Сдача откроется через',
    lockedAnnounce: 'Попытки закончились. Сдача флага откроется в',
    attempts: 'Попыток осталось:',
    of: 'из',
} as const;

const LOW_ATTEMPTS = 3;
const TICK_MS = 1000;

const pointsRules = new Intl.PluralRules('ru-RU');
const POINTS_FORMS: Partial<Record<Intl.LDMLPluralRule, string>> = { one: 'балл', few: 'балла', many: 'баллов' };
const clockFormat = new Intl.DateTimeFormat('ru-RU', { hour: '2-digit', minute: '2-digit' });

const pointsText = (points: number) =>
    `${points} ${POINTS_FORMS[pointsRules.select(points)] ?? 'балла'} начислено`;

type CountdownProps = { lock: FlagLock; onExpire: () => void };

/**
 * Обратный отсчёт до разблокировки. Остаток каждый раз считается от момента разблокировки, а не уменьшается
 * на единицу: в свёрнутой вкладке (Safari, iOS) таймеры замедляются, а время не должно отставать.
 * Перерисовывается только этот элемент.
 */
const LockCountdown = ({ lock, onExpire }: CountdownProps) => {
    const [seconds, setSeconds] = useState(lock.seconds);
    const onExpireRef = useRef(onExpire);

    useEffect(() => {
        onExpireRef.current = onExpire;
    }, [onExpire]);

    useEffect(() => {
        let expired = false;
        const tick = () => {
            if (expired) return;
            const left = Math.max(0, Math.ceil((lock.deadline - Date.now()) / 1000));
            setSeconds(left);
            if (left === 0) {
                expired = true;
                window.clearInterval(timer);
                onExpireRef.current();
            }
        };
        const timer = window.setInterval(tick, TICK_MS);
        const onVisible = () => {
            if (document.visibilityState === 'visible') tick();
        };
        document.addEventListener('visibilitychange', onVisible);
        return () => {
            expired = true;
            window.clearInterval(timer);
            document.removeEventListener('visibilitychange', onVisible);
        };
    }, [lock]);

    return (
        <time className="lab-detail-flag-countdown" dateTime={`PT${seconds}S`}>
            {formatCountdown(seconds)}
        </time>
    );
};

type Props = {
    labId: string;
    alreadySubmitted: boolean;
    earnedPoints: number;
    initialAttempts: FlagAttempts | null;
    initialLock: FlagLock | null;
    onAccepted: (earnedPoints: number) => void;
};

const FlagSubmission = ({ labId, alreadySubmitted, earnedPoints, initialAttempts, initialLock, onAccepted }: Props) => {
    const [flag, setFlag] = useState('');
    const [submitting, setSubmitting] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const [maxAttempts, setMaxAttempts] = useState<number | null>(initialAttempts?.maxAttempts ?? null);
    const [remaining, setRemaining] = useState<number | null>(initialAttempts?.remainingAttempts ?? null);
    const [lock, setLock] = useState<FlagLock | null>(initialLock);
    const inFlight = useRef(false);
    const inputId = useId();
    const statusId = useId();
    const errorId = useId();

    if (alreadySubmitted) {
        return (
            <div className="lab-detail-flag-accepted" role="status">
                <Icon name="checkCircle" size={22} color="currentColor" />
                <div>
                    <p className="lab-detail-flag-accepted-title">{TEXT.accepted}</p>
                    <p className="lab-detail-flag-accepted-points">{pointsText(earnedPoints)}</p>
                </div>
            </div>
        );
    }

    const applyLock = (next: FlagLock | null) => {
        setLock(next);
        if (next) {
            setRemaining(0);
            setError(null);
        }
    };

    const refreshAttempts = async () => {
        try {
            const res = await axiosInstance.get<{ flagAttempts?: FlagAttempts | null }>(`/public/api/v1/laboratories/${labId}`);
            const state = res.data.flagAttempts;
            setMaxAttempts(state?.maxAttempts ?? null);
            setRemaining(state?.remainingAttempts ?? null);
            setLock(state?.isLocked ? lockFromSeconds(state.retryAfterSeconds) : null);
        } catch {
            setRemaining(null);
        }
    };

    const handleExpire = () => {
        setLock(null);
        void refreshAttempts();
    };

    const handleSubmit = async (event: FormEvent<HTMLFormElement>) => {
        event.preventDefault();
        const value = flag.trim();
        if (!value || inFlight.current || lock) return;
        inFlight.current = true;
        setSubmitting(true);
        setError(null);
        try {
            const res = await axiosInstance.post<SubmitFlagResponse>(
                `/public/api/v1/laboratories/${labId}/flag`,
                { flag: value },
            );
            if (res.data.isCorrect) {
                setFlag('');
                onAccepted(res.data.earnedPoints);
                return;
            }
            setError(res.data.message || TEXT.wrong);
            if (res.data.remainingAttempts !== undefined) setRemaining(res.data.remainingAttempts);
            applyLock(lockFromSeconds(res.data.retryAfterSeconds));
        } catch (err) {
            const status = isAxiosError(err) ? err.response?.status : undefined;
            const body = isAxiosError<ApiErrorBody>(err) ? err.response?.data : undefined;
            if (status === 429) {
                applyLock(lockFromSeconds(body?.retryAfterSeconds ?? 60));
            } else if (status && status < 500 && body?.message) {
                setError(body.message);
            } else {
                setError(status ? TEXT.server : TEXT.network);
            }
        } finally {
            inFlight.current = false;
            setSubmitting(false);
        }
    };

    const isLow = remaining !== null && remaining <= LOW_ATTEMPTS;
    const statusText = lock
        ? `${TEXT.lockedAnnounce} ${clockFormat.format(new Date(lock.deadline))}`
        : remaining !== null && maxAttempts !== null
            ? `${TEXT.attempts} ${remaining} ${TEXT.of} ${maxAttempts}`
            : '';

    return (
        <form className="lab-detail-flag-form" onSubmit={handleSubmit} noValidate>
            <label className="lab-detail-visually-hidden" htmlFor={inputId}>{TEXT.label}</label>
            <input
                id={inputId}
                className="lab-detail-flag-input"
                type="text"
                autoComplete="off"
                autoCapitalize="off"
                spellCheck={false}
                placeholder={TEXT.placeholder}
                value={flag}
                onChange={e => setFlag(e.target.value)}
                disabled={Boolean(lock)}
                aria-invalid={error ? true : undefined}
                aria-describedby={[statusText ? statusId : '', error ? errorId : ''].filter(Boolean).join(' ') || undefined}
            />
            <button
                type="submit"
                className="lab-detail-flag-submit"
                disabled={submitting || Boolean(lock) || !flag.trim()}
            >
                {submitting ? TEXT.submitting : TEXT.submit}
            </button>

            {lock && (
                <div className="lab-detail-flag-lock">
                    <Icon name="clock" size={18} color="currentColor" />
                    <div>
                        <p className="lab-detail-flag-lock-title">{TEXT.lockedTitle}</p>
                        <p className="lab-detail-flag-lock-text">
                            {TEXT.lockedBefore} <LockCountdown key={lock.deadline} lock={lock} onExpire={handleExpire} />
                        </p>
                    </div>
                </div>
            )}

            {!lock && remaining !== null && maxAttempts !== null && maxAttempts > 0 && (
                <div className={`lab-detail-flag-meter${isLow ? ' lab-detail-flag-meter--low' : ''}`} aria-hidden="true">
                    <span style={{ width: `${(remaining / maxAttempts) * 100}%` }} />
                </div>
            )}

            <p
                id={statusId}
                className={`lab-detail-flag-attempts${isLow ? ' lab-detail-flag-attempts--low' : ''}${lock ? ' lab-detail-visually-hidden' : ''}`}
                aria-live="polite"
                aria-atomic="true"
            >
                {statusText}
            </p>

            {error && (
                <p id={errorId} className="lab-detail-flag-error" role="alert">{error}</p>
            )}
        </form>
    );
};

export default FlagSubmission;
