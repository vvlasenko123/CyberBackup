import { useLayoutEffect, useState, type RefObject } from 'react';

export type PopoverPlacement = { up: boolean; maxHeight: number };

const MARGIN = 12;
const MIN_HEIGHT = 160;

/**
 * Куда раскрыть всплывающее окно у поля и какой высоты оно может быть, чтобы не уйти за край экрана:
 * вниз, если снизу хватает места, иначе туда, где места больше; высота ограничена свободным местом.
 * Пересчитывается при прокрутке и смене размера окна, пока окно открыто.
 */
export function usePopoverPlacement(anchor: RefObject<HTMLElement | null>, open: boolean, preferredHeight: number): PopoverPlacement {
    const [placement, setPlacement] = useState<PopoverPlacement>({ up: false, maxHeight: preferredHeight });

    useLayoutEffect(() => {
        if (!open) return;
        const update = () => {
            const element = anchor.current;
            if (!element) return;
            const rect = element.getBoundingClientRect();
            const below = window.innerHeight - rect.bottom - MARGIN;
            const above = rect.top - MARGIN;
            const up = below < Math.min(preferredHeight, 280) && above > below;
            const maxHeight = Math.max(MIN_HEIGHT, Math.min(preferredHeight, up ? above : below));
            setPlacement(previous => previous.up === up && previous.maxHeight === maxHeight ? previous : { up, maxHeight });
        };
        update();
        window.addEventListener('resize', update);
        window.addEventListener('scroll', update, true);
        return () => {
            window.removeEventListener('resize', update);
            window.removeEventListener('scroll', update, true);
        };
    }, [anchor, open, preferredHeight]);

    return placement;
}
