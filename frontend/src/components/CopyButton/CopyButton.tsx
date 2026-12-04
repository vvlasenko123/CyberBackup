import { useEffect, useRef, useState } from 'react';
import './CopyButton.css';
import { COPY_TEXT } from './copyText';


type Props = {
    value: string;
    /** Что копируем — для подписи кнопки у программ экранного доступа, например «ключ стенда» */
    label: string;
    className?: string;
};

type CopyState = 'idle' | 'copied' | 'failed';

async function writeClipboard(value: string): Promise<boolean> {
    try {
        if (!navigator.clipboard?.writeText) return false;
        await navigator.clipboard.writeText(value);
        return true;
    } catch {
        return false;
    }
}

export default function CopyButton({ value, label, className = '' }: Props) {
    const [state, setState] = useState<CopyState>('idle');
    const timer = useRef<number | undefined>(undefined);

    useEffect(() => () => window.clearTimeout(timer.current), []);

    const copy = async () => {
        const copied = await writeClipboard(value);
        setState(copied ? 'copied' : 'failed');
        window.clearTimeout(timer.current);
        timer.current = window.setTimeout(() => setState('idle'), copied ? 2000 : 5000);
    };

    return (
        <span className={`copy-button ${className}`}>
            <button type="button" className="copy-button-action" onClick={copy} aria-label={`${COPY_TEXT.idle} ${label}`}>
                {state === 'copied' ? COPY_TEXT.copied : COPY_TEXT.idle}
            </button>
            <span role="status" className={state === 'failed' ? 'copy-button-error' : 'copy-button-sr'}>
                {state === 'copied' ? `${label}: ${COPY_TEXT.copied.toLowerCase()}` : state === 'failed' ? COPY_TEXT.failed : ''}
            </span>
        </span>
    );
}
