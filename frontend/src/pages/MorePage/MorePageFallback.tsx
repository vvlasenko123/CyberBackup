import { Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import './MorePage.css';

/** Заглушка на время загрузки чанка меню «Ещё»: повторяет его раскладку. */
export default function MorePageFallback() {
    return <SkeletonRegion><div className="more-page">
        <Skeleton height={76} className="more-page__skeleton-card" />
        <div className="more-page__list">
            {Array.from({ length: 5 }, (_, i) => <Skeleton key={i} height={60} className="more-page__skeleton-card" />)}
        </div>
    </div></SkeletonRegion>;
}
