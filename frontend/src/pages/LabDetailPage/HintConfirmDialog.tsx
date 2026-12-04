import { Dialog } from '../../components/Dialog/Dialog';
import { HINT_CONFIRM_TEXT } from './labDetailText';

type Props = {
    orderNumber: number;
    penaltyPoints: number;
    busy: boolean;
    onConfirm: () => void;
    onCancel: () => void;
};

/**
 * Подтверждение платной подсказки (разбор концепции С5): цена видна до открытия, фокус — на «Не открывать»,
 * чтобы случайное нажатие не стоило баллов. На телефоне окно — шторка снизу с учётом safe-area.
 */
export default function HintConfirmDialog({ orderNumber, penaltyPoints, busy, onConfirm, onCancel }: Props) {
    return (
        <Dialog title={HINT_CONFIRM_TEXT.title} description={HINT_CONFIRM_TEXT.body(orderNumber, penaltyPoints)}
            role="alertdialog" size="sm" busy={busy} onClose={onCancel}
            footer={<>
                <button type="button" className="lab-hint-dialog__cancel" onClick={onCancel} disabled={busy} data-autofocus>
                    {HINT_CONFIRM_TEXT.cancel}
                </button>
                <button type="button" className="lab-hint-dialog__confirm" onClick={onConfirm} disabled={busy}>
                    {busy ? HINT_CONFIRM_TEXT.busy : HINT_CONFIRM_TEXT.confirm(penaltyPoints)}
                </button>
            </>}>
            {null}
        </Dialog>
    );
}
