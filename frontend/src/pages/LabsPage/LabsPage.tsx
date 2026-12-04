import { ListSkeleton, Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import { lazy, Suspense } from 'react';
import { Navigate, useNavigate, useSearchParams } from 'react-router-dom';
import { legacyReportsPath, REVIEW_PATH } from '../../features/review/reviewApi';
import TeacherLabsPanel from './TeacherLabsPanel';
import { useTeacherLabs } from './useTeacherLabs';
import StudentLabsSkeleton from './StudentLabsSkeleton';

// CB-23: список студента (поиск, сроки, мобильные карточки) — отдельным чанком, чтобы не раздувать основной бандл
const StudentLabs = lazy(() => import('./StudentLabs'));
import './LabsPage.css';

const STAFF_TEXT = {
    title: 'Мои лабораторные',
    create: '+ Создать лабораторную',
    review: 'Проверка отчётов →',
} as const;

/** Работы преподавателя: экран только для ПК (на телефоне его закрывает DeviceGate). Очередь отчётов — отдельный экран. */
const StaffLabs = ({ role }: { role: string }) => {
    const navigate = useNavigate();
    const [searchParams] = useSearchParams();
    const teacherLabs = useTeacherLabs(role === 'teacher');

    if (searchParams.get('tab') === 'reports') return <Navigate to={legacyReportsPath(searchParams)} replace />;

    if (role === 'teacher' && !teacherLabs.settled) {
        return <div className="labs-page">
            <SkeletonRegion><Skeleton width="35%" height={40} /></SkeletonRegion>
            <div className="labs-block">
                <h3 className="labs-block-title"><Skeleton width={180} /></h3>
                <ListSkeleton rows={5} itemClassName="labs-teacher-lab-card" listClassName="labs-teacher-labs-list" />
            </div>
        </div>;
    }

    return (
        <div className="labs-page">
            {role === 'teacher' && (
                <>
                    <div className="labs-teacher-toolbar">
                        {/* UI-12: заголовок со счётчиком, а не вкладка; очередь отчётов — обычная ссылка рядом с действиями */}
                        <h2 className="labs-teacher-heading">
                            {STAFF_TEXT.title}
                            <span className="labs-teacher-tab-count">{teacherLabs.activeTotal ?? 0}</span>
                        </h2>
                        <div className="labs-teacher-actions">
                            <button type="button" className="labs-teacher-review-link" onClick={() => navigate(REVIEW_PATH)}>
                                {STAFF_TEXT.review}
                            </button>
                            <button className="labs-page-create-btn" onClick={() => navigate('/labs/create')}>
                                {STAFF_TEXT.create}
                            </button>
                        </div>
                    </div>

                    {/* Список лаб препода: фильтр архива, копирование и архив (CB-21) */}
                    <TeacherLabsPanel labs={teacherLabs} />
                </>
            )}
        </div>
    );
};

/** CB-23: студенту — список работ с поиском и сроками (и на телефоне), преподавателю — прежний экран для ПК. */
const LabsPage = () => {
    const role = localStorage.getItem('user_role') || 'student';
    return role === 'student'
        ? <Suspense fallback={<StudentLabsSkeleton />}><StudentLabs /></Suspense>
        : <StaffLabs role={role} />;
};

export default LabsPage;
