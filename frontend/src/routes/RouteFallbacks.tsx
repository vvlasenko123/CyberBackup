// Заглушки Suspense для ленивых маршрутов: повторяют состояние загрузки самих страниц,
// чтобы между загрузкой чанка и загрузкой данных раскладка не прыгала (CLS).
// Стили страниц подключены здесь, а не в их чанках: без них заглушка была бы без раскладки.
import {
    ProgressSkeleton, Skeleton, SkeletonRegion, TableSkeleton,
} from '../components/Skeleton/Skeleton';
import '../pages/ProgressPage/ProgressPage.css';
import { StudentGradebookSkeleton, TeacherGradebookSkeleton } from '../pages/StatementPage/StatementSkeleton';
import {
    CalendarHeader, CalendarLayout, CalendarLegend, DesktopCalendarSkeleton, MobileCalendarSkeleton, NearestDeadlineSkeleton,
} from '../pages/CalendarPage/CalendarSkeleton';
import { useIsDesktop } from '../hooks/useIsDesktop';
import '../pages/GroupsPage/GroupsPage.css';
import '../pages/GroupDetailPage/GroupDetailPage.css';
import '../pages/UsersPage/UsersPage.css';
import {
    QuestionCreatePageSkeleton, QuestionDetailPageSkeleton, QuestionsListSkeleton,
} from '../pages/QuestionsPage/QuestionsSkeleton';
import { UsersPageSkeleton } from '../pages/UsersPage/UsersSkeleton';
import { GroupDetailSkeleton } from '../pages/GroupDetailPage/GroupSkeleton';

// Ведомость преподавателя открывают teacher и admin (StatementPage), остальные видят свою
const isGradebookStaff = () => {
    const role = localStorage.getItem('user_role');
    return role === 'teacher' || role === 'admin';
};

// Кнопку «Добавить событие» страница показывает teacher и admin (CalendarPage)
const canCreateEvents = () => {
    const role = localStorage.getItem('user_role');
    return role === 'teacher' || role === 'admin';
};

const isStaff = () => {
    const role = localStorage.getItem('user_role');
    return role === 'teacher' || role === 'admin' || role === 'superAdmin';
};

export function ProgressFallback() {
    return <div className="prog-page"><ProgressSkeleton /></div>;
}

export function StatementFallback() {
    return isGradebookStaff() ? <TeacherGradebookSkeleton /> : <StudentGradebookSkeleton />;
}

export function CalendarFallback() {
    const isDesktop = useIsDesktop();
    return <div className={`cal-page${isDesktop ? '' : ' cal-page--mobile'}`}>
        <CalendarHeader canCreate={canCreateEvents()} />
        <CalendarLegend />
        <CalendarLayout aside={<NearestDeadlineSkeleton />}>
            {isDesktop ? <DesktopCalendarSkeleton /> : <MobileCalendarSkeleton />}
        </CalendarLayout>
    </div>;
}

export function GroupsFallback() {
    return <div className="groups-page">
        <SkeletonRegion><div className="groups-header"><Skeleton width={180} height={40} /></div></SkeletonRegion>
        <TableSkeleton columns={4} tableClassName="groups-table" cardClassName="groups-table-wrap" />
    </div>;
}

export function GroupDetailFallback() {
    return <GroupDetailSkeleton />;
}

export function UsersFallback() {
    return <UsersPageSkeleton />;
}

export function QuestionsFallback() {
    return <QuestionsListSkeleton teacher={isStaff()} />;
}

export function QuestionFormFallback() {
    return <QuestionCreatePageSkeleton />;
}

export function QuestionDetailFallback() {
    return <QuestionDetailPageSkeleton />;
}
