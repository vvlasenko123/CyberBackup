import type { ReactNode } from 'react';

interface MessageScreenProps {
    title: string;
    text: string;
    headingRef?: React.Ref<HTMLHeadingElement>;
    children?: ReactNode;
    /** Текст объявляется сразу (успех, итог операции). */
    live?: boolean;
}

/** Экран-сообщение: заголовок, пояснение и действия. */
export function MessageScreen({ title, text, headingRef, children, live }: MessageScreenProps) {
    return (
        <>
            <h1 className="login-form__title recovery-title" tabIndex={-1} ref={headingRef}>{title}</h1>
            <p className="login-form__subtitle recovery-subtitle" role={live ? 'status' : undefined}>{text}</p>
            {children}
        </>
    );
}
