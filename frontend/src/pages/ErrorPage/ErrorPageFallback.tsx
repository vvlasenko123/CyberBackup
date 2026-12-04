/** Пока грузится чанк страницы ошибки: тот же тёмный фон без текста, чтобы экран не мигал белым. */
export default function ErrorPageFallback() {
    return <div style={{ minHeight: '100dvh', background: 'var(--page-bg)' }} aria-busy="true" />;
}
