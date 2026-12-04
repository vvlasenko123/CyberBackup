import { DetailSkeleton, Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import { useIsPhone } from '../../hooks/useIsPhone';
import './LabDetailPage.css';

/**
 * Скелетон карточки работы: на широком экране — прежняя раскладка с боковой панелью,
 * на телефоне — стопка макета 121 (назад, заголовок, бейджи, задание, карточки, кнопка внизу).
 */
export default function LabDetailSkeleton() {
    const isPhone = useIsPhone();
    // Мобильная карточка есть только у студента; экран преподавателя остаётся десктопным
    if (!isPhone || localStorage.getItem('user_role') !== 'student') {
        return <DetailSkeleton className="lab-detail-page" layoutClassName="lab-detail-content" sidebarClassName="lab-detail-sidebar"
            panelClassName="lab-detail-card" sidebarPanelClassName="lab-detail-sidebar-card" />;
    }
    return (
        <SkeletonRegion label="Загружаем работу"><div className="lab-m">
            <div className="lab-m-skeleton-back"><Skeleton width={150} height={22} /></div>
            <div className="lab-m-head">
                <Skeleton width="70%" height={30} />
                <div className="lab-m-badges"><Skeleton width={76} height={30} /><Skeleton width={96} height={30} /><Skeleton width={70} height={30} /></div>
            </div>
            <div className="lab-m-section"><Skeleton width={110} height={24} /><Skeleton height={16} /><Skeleton height={16} /><Skeleton width="60%" height={16} /></div>
            <Skeleton height={130} className="lab-m-skeleton-card" />
            <Skeleton height={110} className="lab-m-skeleton-card" />
        </div></SkeletonRegion>
    );
}
