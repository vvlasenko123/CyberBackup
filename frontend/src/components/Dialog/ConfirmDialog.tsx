import type { ReactNode } from 'react';
import { Dialog } from './Dialog';
import { ErrorBanner } from '../ErrorBanner/ErrorBanner';
import type { ApiErrorInfo } from '../../utils/apiError';
import './ConfirmDialog.css';

const CONFIRM_TEXT = { cancel: 'Отмена' } as const;

type Props = {
    title: string;
    /** Что случится после подтверждения — коротко и честно. */
    description: ReactNode;
    confirmLabel: string;
    busyLabel?: string;
    cancelLabel?: string;
    /** Опасное действие (удаление) — красная кнопка. */
    danger?: boolean;
    busy?: boolean;
    error?: ApiErrorInfo | string | null;
    onConfirm: () => void;
    onCancel: () => void;
};

/**
 * Подтверждение вместо системного `confirm()`: общий Dialog (фокус внутри, Escape, на телефоне — шторка),
 * фокус по умолчанию на «Отмена», чтобы Enter не удалял случайно. Пока идёт запрос, окно не закрывается.
 */
export function ConfirmDialog({
    title, description, confirmLabel, busyLabel, cancelLabel = CONFIRM_TEXT.cancel, danger = false, busy = false, error, onConfirm, onCancel,
}: Props) {
    return (
        <Dialog title={title} description={description} role="alertdialog" size="sm" busy={busy} onClose={onCancel}
            footer={<>
                <button type="button" className="confirm-dialog__btn confirm-dialog__btn--secondary" onClick={onCancel} disabled={busy} data-autofocus>
                    {cancelLabel}
                </button>
                <button type="button" className={`confirm-dialog__btn ${danger ? 'confirm-dialog__btn--danger' : 'confirm-dialog__btn--primary'}`}
                    onClick={onConfirm} disabled={busy}>
                    {busy && busyLabel ? busyLabel : confirmLabel}
                </button>
            </>}>
            {error ? <ErrorBanner error={error} /> : null}
        </Dialog>
    );
}
