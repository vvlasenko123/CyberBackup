import { ListSkeleton, Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import '../../components/HeroPanel/HeroPanel.css';
import './GroupDetailPage.css';

/** Группа до загрузки (макет m13): крошка, геройская шапка, вкладки и две колонки состава — те же размеры. */
export function GroupDetailSkeleton() {
    return <div className="gdp-page">
        <SkeletonRegion className="gdp-breadcrumb" label="Загрузка группы"><Skeleton text width={160} /></SkeletonRegion>
        <div className="hero-panel gdp-hero" aria-hidden="true">
            <div>
                <p className="hero-panel__title gdp-hero__title"><Skeleton text width={140} /></p>
                <p className="hero-panel__sub"><Skeleton text width={300} /></p>
            </div>
            <div className="gdp-hero__actions">
                <span className="hero-panel__secondary gdp-hero__btn">Импортировать в эту группу</span>
                <span className="hero-panel__primary gdp-hero__btn">Назначить работу</span>
            </div>
        </div>
        <div className="gdp-tabs" aria-hidden="true"><Skeleton width={420} height={40} /></div>
        <div className="gdp-layout">
            <section className="gdp-section"><ListSkeleton variant="row" rows={5} /></section>
            <section className="gdp-section"><SkeletonRegion><Skeleton height={44} /></SkeletonRegion></section>
        </div>
    </div>;
}

/** Таблица работ группы до ответа: заголовки и строки той же высоты. */
export function GroupWorksSkeleton() {
    return <SkeletonRegion className="gdp-works" label="Загрузка работ группы">
        {Array.from({ length: 4 }, (_, i) => <div className="gdp-work" key={i}>
            <Skeleton text width="60%" />
            <Skeleton text width={60} />
            <Skeleton height={8} />
            <Skeleton width={90} height={26} />
        </div>)}
    </SkeletonRegion>;
}
