import { useEffect, useRef, type ReactNode } from 'react';
import { Link } from 'react-router-dom';
import './ErrorPage.css';

const ERROR_PAGE_TEXT = {
    home: 'Вернуться на главную',
    brand: 'NeoLab',
} as const;

interface ErrorPageProps {
    /** Крупный номер ошибки, как в макете (стр. 116–117). */
    code: string;
    title: string;
    description?: string;
    /** Дополнительное действие под основной кнопкой. */
    secondary?: ReactNode;
}

/**
 * Полноэкранная страница ошибки по макетам 401/404: тёмный фон с фирменной сеткой поверх синего свечения,
 * красный номер, заголовок, основная кнопка «Вернуться на главную».
 */
export function ErrorPage({ code, title, description, secondary }: ErrorPageProps) {
    const headingRef = useRef<HTMLHeadingElement>(null);

    useEffect(() => {
        const previous = document.title;
        document.title = `${title} · ${ERROR_PAGE_TEXT.brand}`;
        // Переход внутри SPA не объявляется скринридеру — переносим фокус на заголовок
        headingRef.current?.focus();
        return () => { document.title = previous; };
    }, [title]);

    return (
        <main className="error-page">
            <div className="error-page__glow" aria-hidden="true" />
            <div className="error-page__content">
                <p className="error-page__brand" aria-hidden="true">Neo<span>Lab</span></p>
                <p className="error-page__code" aria-hidden="true">{code}</p>
                <h1 className="error-page__title" ref={headingRef} tabIndex={-1}>
                    <span className="visually-hidden">Ошибка {code}. </span>{title}
                </h1>
                {description && <p className="error-page__description">{description}</p>}
                <div className="error-page__actions">
                    <Link to="/dashboard" className="error-page__primary">{ERROR_PAGE_TEXT.home}</Link>
                    {secondary}
                </div>
            </div>
        </main>
    );
}
