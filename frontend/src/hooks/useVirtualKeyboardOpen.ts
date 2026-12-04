import { useEffect, useState } from 'react';

/** Типы полей, у которых нет экранной клавиатуры. */
const NON_TEXT_INPUTS = new Set(['button', 'checkbox', 'color', 'file', 'hidden', 'image', 'radio', 'range', 'reset', 'submit']);
/** Насколько видимая область должна стать ниже окна, чтобы считать клавиатуру открытой (с запасом на панели браузера). */
const KEYBOARD_MIN_HEIGHT = 120;

const isEditable = (element: Element | null): boolean => {
    if (!(element instanceof HTMLElement)) return false;
    if (element.isContentEditable || element.tagName === 'TEXTAREA') return true;
    return element instanceof HTMLInputElement && !NON_TEXT_INPUTS.has(element.type);
};

/**
 * Открыта ли экранная клавиатура (iOS Safari, Chrome на Android): фокус в текстовом поле и видимая область
 * (visualViewport) заметно ниже окна. Масштаб учитывается, чтобы приближение пальцами не считалось клавиатурой.
 * Без visualViewport всегда false — нижние панели тогда просто остаются на месте.
 */
export function useVirtualKeyboardOpen(): boolean {
    const [open, setOpen] = useState(false);

    useEffect(() => {
        const viewport = window.visualViewport;
        if (!viewport) return;
        let timer: number | undefined;
        const update = () => {
            const covered = window.innerHeight - viewport.height * viewport.scale;
            setOpen(isEditable(document.activeElement) && covered > KEYBOARD_MIN_HEIGHT);
        };
        // focusout приходит раньше focusin следующего поля — проверяем после того, как фокус «осядет»
        const later = () => {
            window.clearTimeout(timer);
            timer = window.setTimeout(update, 60);
        };
        viewport.addEventListener('resize', update);
        document.addEventListener('focusin', later);
        document.addEventListener('focusout', later);
        update();
        return () => {
            window.clearTimeout(timer);
            viewport.removeEventListener('resize', update);
            document.removeEventListener('focusin', later);
            document.removeEventListener('focusout', later);
        };
    }, []);

    return open;
}
