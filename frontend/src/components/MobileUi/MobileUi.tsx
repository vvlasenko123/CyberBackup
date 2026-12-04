import type { ReactNode } from 'react';
import { useVirtualKeyboardOpen } from '../../hooks/useVirtualKeyboardOpen';
import './MobileUi.css';

const MOBILE_UI_TEXT = { back: 'Назад' } as const;

const ArrowLeft = () => (
    <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round"
        strokeLinejoin="round" aria-hidden="true">
        <path d="M19 12H5" /><path d="M12 19l-7-7 7-7" />
    </svg>
);

/**
 * Строка «← Раздел» мобильных подэкранов (макеты 121–126, UI Kit 128). Липнет к верху прокрутки
 * и учитывает вырез экрана (safe-area-inset-top), потому что общая шапка на этих экранах скрыта.
 */
export function MobileBackBar({ label, onBack }: { label: string; onBack: () => void }) {
    return (
        <div className="m-backbar">
            <button type="button" className="m-backbar__button" onClick={onBack} aria-label={`${MOBILE_UI_TEXT.back}: ${label}`}>
                <ArrowLeft />
                <span className="m-backbar__label">{label}</span>
            </button>
        </div>
    );
}

/**
 * Закреплённая внизу панель с основным действием экрана («Загрузить отчёт», «Отправить отчёт»):
 * отступ снизу — safe-area, высота учтена в scroll-padding прокрутки, чтобы фокус не прятался под ней.
 * Пока открыта экранная клавиатура, панель убирается и не закрывает поле ввода.
 */
export function MobileActionBar({ children, note }: { children: ReactNode; note?: ReactNode }) {
    const keyboardOpen = useVirtualKeyboardOpen();
    return (
        <>
            <div className={`m-actionbar-spacer${note ? ' m-actionbar-spacer--tall' : ''}`} aria-hidden="true" />
            <div className="m-actionbar" hidden={keyboardOpen} data-testid="mobile-action-bar">
                {note && <p className="m-actionbar__note">{note}</p>}
                <div className="m-actionbar__actions">{children}</div>
            </div>
        </>
    );
}
