import { useEffect, useId, useRef, useState } from 'react';
import CopyButton from '../CopyButton/CopyButton';
import { Skeleton } from '../Skeleton/Skeleton';
import { apiErrorMessage, fetchFlagSecret, isAbort, regenerateFlagSecret, type FlagSecret } from './flagSettings';
import { SECRET_TEXT } from './secretText';


type State =
    | { kind: 'hidden' }
    | { kind: 'loading' }
    | { kind: 'error'; message: string }
    | { kind: 'shown'; secret: FlagSecret };

export default function FlagSecretPanel({ labId }: { labId: string }) {
    const id = useId();
    const [state, setState] = useState<State>({ kind: 'hidden' });
    const [confirming, setConfirming] = useState(false);
    const [regenerating, setRegenerating] = useState(false);
    const [notice, setNotice] = useState<{ ok: boolean; text: string } | null>(null);
    const controller = useRef<AbortController | null>(null);
    const confirmButton = useRef<HTMLButtonElement>(null);

    useEffect(() => () => controller.current?.abort(), []);
    useEffect(() => { if (confirming) confirmButton.current?.focus(); }, [confirming]);

    const request = () => {
        controller.current?.abort();
        controller.current = new AbortController();
        return controller.current.signal;
    };

    const load = async () => {
        setNotice(null);
        setState({ kind: 'loading' });
        try {
            const secret = await fetchFlagSecret(labId, request());
            setState({ kind: 'shown', secret });
        } catch (error) {
            if (!isAbort(error)) setState({ kind: 'error', message: apiErrorMessage(error, SECRET_TEXT.loadError) });
        }
    };

    const regenerate = async () => {
        setRegenerating(true);
        setNotice(null);
        try {
            const secret = await regenerateFlagSecret(labId, request());
            setState({ kind: 'shown', secret });
            setConfirming(false);
            setNotice({ ok: true, text: SECRET_TEXT.regenerated });
        } catch (error) {
            if (!isAbort(error)) setNotice({ ok: false, text: apiErrorMessage(error, SECRET_TEXT.regenerateError) });
        } finally {
            setRegenerating(false);
        }
    };

    return (
        <div className="lab-flag-secret" aria-labelledby={`${id}-title`} role="group">
            <p className="lab-flag-secret-title" id={`${id}-title`}>{SECRET_TEXT.title}</p>
            <p className="lab-flag-hint">{SECRET_TEXT.hint}</p>

            {state.kind === 'hidden' && (
                <button type="button" className="lab-flag-btn" onClick={load}>{SECRET_TEXT.show}</button>
            )}

            {state.kind === 'loading' && (
                <div role="status" aria-label={SECRET_TEXT.loading} className="lab-flag-secret-skeleton">
                    <Skeleton height={44} />
                </div>
            )}

            {state.kind === 'error' && (
                <div role="alert" className="lab-flag-error-box">
                    <span>{state.message}</span>
                    <button type="button" className="lab-flag-btn" onClick={load}>{SECRET_TEXT.retry}</button>
                </div>
            )}

            {state.kind === 'shown' && (
                <>
                    <div className="lab-flag-secret-value">
                        <code className="lab-flag-mono" aria-label={SECRET_TEXT.title}>{state.secret.secret}</code>
                        <div className="lab-flag-secret-actions">
                            <CopyButton value={state.secret.secret} label={SECRET_TEXT.copyLabel} />
                            <button type="button" className="lab-flag-btn lab-flag-btn--ghost"
                                onClick={() => { setState({ kind: 'hidden' }); setConfirming(false); setNotice(null); }}>
                                {SECRET_TEXT.hide}
                            </button>
                        </div>
                    </div>
                    <p className="lab-flag-hint">{SECRET_TEXT.template}: <code className="lab-flag-mono">{state.secret.template}</code></p>

                    {!confirming && (
                        <button type="button" className="lab-flag-btn lab-flag-btn--danger" onClick={() => setConfirming(true)}>
                            {SECRET_TEXT.regenerate}
                        </button>
                    )}

                    {confirming && (
                        <div className="lab-flag-confirm" role="alertdialog" aria-labelledby={`${id}-confirm`}
                            aria-describedby={`${id}-confirm-text`}>
                            <p className="lab-flag-confirm-title" id={`${id}-confirm`}>{SECRET_TEXT.confirmTitle}</p>
                            <p className="lab-flag-hint" id={`${id}-confirm-text`}>{SECRET_TEXT.confirmText}</p>
                            <div className="lab-flag-secret-actions">
                                <button ref={confirmButton} type="button" className="lab-flag-btn lab-flag-btn--danger"
                                    onClick={regenerate} disabled={regenerating}>
                                    {regenerating ? SECRET_TEXT.regenerating : SECRET_TEXT.confirm}
                                </button>
                                <button type="button" className="lab-flag-btn lab-flag-btn--ghost"
                                    onClick={() => setConfirming(false)} disabled={regenerating}>
                                    {SECRET_TEXT.cancel}
                                </button>
                            </div>
                        </div>
                    )}
                </>
            )}

            {notice && (
                <p role={notice.ok ? 'status' : 'alert'} className={notice.ok ? 'lab-flag-success' : 'lab-flag-error'}>
                    {notice.text}
                </p>
            )}
        </div>
    );
}
