import { Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import '../../components/HeroPanel/HeroPanel.css';
import './ReviewQueuePage.css';

const LOADING = 'Загрузка очереди проверки';
const COLUMNS = 6;

/** Шапка очереди на время загрузки: та же высота панели, что у итоговой. */
export function ReviewQueueHeroSkeleton() {
    return <SkeletonRegion label={LOADING} className="rq-hero-skeleton">
        <div className="hero-panel rq-hero">
            <div className="rq-hero__copy">
                <p className="hero-panel__kicker"><Skeleton text width={140} /></p>
                <h2 className="hero-panel__title"><Skeleton text width="55%" /></h2>
                <p className="hero-panel__sub"><Skeleton text width="85%" /></p>
            </div>
        </div>
    </SkeletonRegion>;
}

/** Таблица очереди на время загрузки: те же колонки и высота строк. */
export function ReviewQueueTableSkeleton({ rows = 6 }: { rows?: number }) {
    return <SkeletonRegion label={LOADING}>
        <div className="rq-table-wrap">
            <table className="rq-table">
                <thead><tr>{Array.from({ length: COLUMNS }, (_, col) => <th key={col}><Skeleton height={12} width={col === 5 ? 0 : 70} /></th>)}</tr></thead>
                <tbody>
                    {Array.from({ length: rows }, (_, row) => (
                        <tr key={row}>
                            <td className="rq-col--student"><span className="rq-student"><Skeleton width={32} height={32} className="rq-avatar-skeleton" /><Skeleton width={130 - row % 3 * 16} height={14} /></span></td>
                            <td className="rq-col--group"><Skeleton width={56} height={14} /></td>
                            <td className="rq-col--lab"><Skeleton width={150 - row % 2 * 30} height={14} /></td>
                            <td className="rq-col--meta"><Skeleton width={84} height={26} /></td>
                            <td className="rq-col--meta"><Skeleton width={56} height={14} /></td>
                            <td className="rq-col--action"><Skeleton width={104} height={36} /></td>
                        </tr>
                    ))}
                </tbody>
            </table>
        </div>
    </SkeletonRegion>;
}

/** Заглушка ленивого чанка: шапка, панель фильтров и таблица. */
export default function ReviewQueueSkeleton() {
    return <div className="rq-page">
        <ReviewQueueHeroSkeleton />
        <SkeletonRegion label={LOADING}>
            <div className="rq-toolbar">
                <Skeleton width={420} height={44} />
                <div className="rq-filters"><Skeleton width={220} height={44} /><Skeleton width={150} height={44} /><Skeleton width={150} height={44} /><Skeleton width={150} height={44} /></div>
            </div>
        </SkeletonRegion>
        <ReviewQueueTableSkeleton />
    </div>;
}
