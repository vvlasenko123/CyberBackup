import { useEffect, useRef, useState } from 'react';
import { Dialog } from '../../components/Dialog/Dialog';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import { archiveLaboratory, deleteLaboratory, unarchiveLaboratory } from './labLifecycleApi';
import { LAB_ACTION_TEXT, type LabAction } from './labLifecycleText';
import './labLifecycle.css';

export type { LabAction };


/** Итог действия: delete при наличии сдач превращается в архив. */
export type LabActionOutcome = 'archived' | 'unarchived' | 'deleted';

type Props = {
    action: LabAction;
    lab: { id: string; title: string };
    onClose: () => void;
    onDone: (outcome: LabActionOutcome) => void;
};


const CANCEL = 'Отмена';

export default function LabActionDialog({ action, lab, onClose, onDone }: Props) {
    const text = LAB_ACTION_TEXT[action];
    const [busy, setBusy] = useState(false);
    const [failure, setFailure] = useState<ApiErrorInfo | null>(null);
    const abortRef = useRef<AbortController | null>(null);
    useEffect(() => () => abortRef.current?.abort(), []);

    const confirm = async () => {
        if (busy) return;
        setBusy(true);
        setFailure(null);
        const controller = new AbortController();
        abortRef.current = controller;
        try {
            if (action === 'archive') {
                await archiveLaboratory(lab.id, controller.signal);
                onDone('archived');
            } else if (action === 'unarchive') {
                await unarchiveLaboratory(lab.id, controller.signal);
                onDone('unarchived');
            } else {
                const result = await deleteLaboratory(lab.id, controller.signal);
                onDone(result.result === 'archived' ? 'archived' : 'deleted');
            }
        } catch (error) {
            const info = parseApiError(error, { fallback: text.fallback });
            if (!info.isCancelled) setFailure(info);
        } finally {
            if (!controller.signal.aborted) setBusy(false);
        }
    };

    return (
        <Dialog title={text.title} onClose={onClose} busy={busy} size="sm" role="alertdialog"
            footer={<>
                <button type="button" className="lc-btn lc-btn--secondary" onClick={onClose} disabled={busy} data-autofocus>{CANCEL}</button>
                <button type="button" className={`lc-btn ${action === 'delete' ? 'lc-btn--danger' : 'lc-btn--primary'}`}
                    onClick={() => void confirm()} disabled={busy}>{busy ? text.busy : text.confirm}</button>
            </>}>
            <div className="lc-form">
                {failure && <ErrorBanner error={failure} />}
                <p className="lc-confirm-text">{text.body(lab.title)}</p>
            </div>
        </Dialog>
    );
}
