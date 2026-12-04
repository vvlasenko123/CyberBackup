import { Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import { ANALYTICS_LOADING } from './analyticsLoadingText';

/** Плитки, графики и таблица — той же сетки и высоты, что и данные (без сдвига раскладки). */
export function AnalyticsContentSkeleton() {
    return (
        <SkeletonRegion className="anl-content" label={ANALYTICS_LOADING}>
            <Skeleton width={320} height={18} />
            <div className="anl-kpis">
                {Array.from({ length: 5 }, (_, i) => (
                    <div className="anl-kpi" key={i}>
                        <Skeleton width="55%" height={14} />
                        <Skeleton width={72} height={32} className="anl-kpi__skeleton-value" />
                        <Skeleton width="70%" height={12} />
                    </div>
                ))}
            </div>
            <div className="anl-charts">
                {[0, 1].map(i => (
                    <div className="anl-card" key={i}>
                        <div className="anl-card__head"><div className="anl-card__titles">
                            <Skeleton width="45%" height={18} />
                            <Skeleton width="80%" height={12} />
                        </div></div>
                        <Skeleton height={220} />
                    </div>
                ))}
            </div>
            <div className="anl-card anl-card--wide">
                <div className="anl-card__head"><div className="anl-card__titles">
                    <Skeleton width="30%" height={18} />
                    <Skeleton width="60%" height={12} />
                </div></div>
                {Array.from({ length: 5 }, (_, i) => (
                    <div className="anl-skeleton-row" key={i}>
                        <Skeleton width={`${60 - (i % 3) * 10}%`} height={16} />
                        <Skeleton width={80} height={16} />
                    </div>
                ))}
            </div>
        </SkeletonRegion>
    );
}

/** Заглушка ленивого маршрута и первой загрузки: панель фильтров + содержимое. */
export function AnalyticsPageSkeleton() {
    return (
        <div className="anl-page">
            <SkeletonRegion className="anl-toolbar" label={ANALYTICS_LOADING}>
                <div className="anl-toolbar__skeleton">
                    <Skeleton width={200} height={44} />
                    <Skeleton width={300} height={44} />
                    <Skeleton width={220} height={36} />
                </div>
            </SkeletonRegion>
            <Skeleton width="min(560px, 100%)" height={16} />
            <AnalyticsContentSkeleton />
        </div>
    );
}
