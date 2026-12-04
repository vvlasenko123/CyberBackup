// Только раскладка и токены: остальные стили грузятся вместе с ленивой страницей
import './AnalyticsLayout.css';
import { AnalyticsPageSkeleton } from './AnalyticsSkeleton';

/** Заглушка Suspense для ленивой страницы аналитики: совпадает с её первым скелетоном. */
export default function AnalyticsPageFallback() {
    return <AnalyticsPageSkeleton />;
}
