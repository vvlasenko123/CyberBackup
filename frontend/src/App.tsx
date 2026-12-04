import { BrowserRouter, Routes, Route, Navigate, useLocation } from 'react-router-dom';
import { lazy, Suspense, type ReactNode } from 'react';

import ProtectedRoute from './components/ProtectedRoute';
import { AppLayout } from './components/AppLayout/AppLayout';
import { useIsDesktop } from './hooks/useIsDesktop';
import DesktopOnlyScreen from './pages/DesktopOnly/DesktopOnlyScreen';

import LogOut from './pages/LogOut';

import LoginPage from './pages/LoginPage/LoginPage';
import DashboardPage from './pages/DashboardPage/DashboardPage';
import LabsPage from './pages/LabsPage/LabsPage';
import { LabWizardSkeleton } from './features/labWizard/LabWizardSkeleton';
// Стили страницы остаются в основном CSS: заглушка Suspense совпадает с её собственным скелетоном, без сдвига раскладки
import './pages/LabDetailPage/LabDetailPage.css';
import LabReportSkeleton from './pages/LabReportPage/LabReportSkeleton';
import LabDetailSkeleton from './pages/LabDetailPage/LabDetailSkeleton';
import ChangePasswordPage from './pages/ChangePasswordPage/ChangePasswordPage';
import TeacherReportSkeleton from './pages/TeacherReportDetailPage/TeacherReportSkeleton';
import ReviewQueueSkeleton from './pages/ReviewQueuePage/ReviewQueueSkeleton';
import ProfilePageFallback from './pages/ProfilePage/ProfilePageFallback';
import ErrorPageFallback from './pages/ErrorPage/ErrorPageFallback';
import RecoveryPageFallback from './pages/PasswordRecovery/RecoveryPageFallback';
import { ForumCreateSkeleton, ForumListSkeleton, ForumTopicSkeleton } from './pages/ForumPage/ForumParts';

const ProfilePage = lazy(() => import('./pages/ProfilePage/ProfilePage'));
// Экраны с просмотрщиком отчёта (ReportPreview) — отдельными чанками
const LabReportPage = lazy(() => import('./pages/LabReportPage/LabReportPage'));
// Очередь «Проверка» (редизайн, макет m04) — отдельный экран преподавателя и админа
const ReviewQueuePage = lazy(() => import('./pages/ReviewQueuePage/ReviewQueuePage'));
const TeacherReportDetailPage = lazy(() => import('./pages/TeacherReportDetailPage/TeacherReportDetailPage'));
// Переписка с карточками вложений — отдельный чанк; заглушка повторяет скелетон самой страницы
const QuestionDetailPage = lazy(() => import('./pages/QuestionDetailPage/QuestionDetailPage'));
// Страницы ошибок открываются редко — отдельный чанк, чтобы не утяжелять основной
const NotFound = lazy(() => import('./pages/NotFound'));
const Unauthorized = lazy(() => import('./pages/Unauthorized'));
// Восстановление пароля и подтверждение адреса (CB-20) — по ссылкам из писем, отдельными чанками
const ForgotPasswordPage = lazy(() => import('./pages/PasswordRecovery/ForgotPasswordPage'));
const ResetPasswordPage = lazy(() => import('./pages/PasswordRecovery/ResetPasswordPage'));
const ConfirmEmailPage = lazy(() => import('./pages/PasswordRecovery/ConfirmEmailPage'));
import AnalyticsPageFallback from './pages/AnalyticsPage/AnalyticsPageFallback';

const AnalyticsPage = lazy(() => import('./pages/AnalyticsPage/AnalyticsPage'));
import { isMobileReady } from './utils/mobileReady';
import {
    CalendarFallback, GroupDetailFallback, GroupsFallback, ProgressFallback, QuestionDetailFallback, QuestionFormFallback, QuestionsFallback,
    StatementFallback, UsersFallback,
} from './routes/RouteFallbacks';
import MorePageFallback from './pages/MorePage/MorePageFallback';

const LabDetailPage = lazy(() => import('./pages/LabDetailPage/LabDetailPage'));
// CB-23: меню «Ещё» нижней навигации студента на телефоне
const MorePage = lazy(() => import('./pages/MorePage/MorePage'));
// CB-17: форум грузится отдельными чанками; заглушки повторяют раскладку экранов
const ForumPage = lazy(() => import('./pages/ForumPage/ForumPage'));
const ForumTopicPage = lazy(() => import('./pages/ForumPage/ForumTopicPage'));
const ForumCreatePage = lazy(() => import('./pages/ForumPage/ForumCreatePage'));

// Формы работы преподавателя (CB-18: настройки флага, секрет стенда) — отдельными чанками
const LabCreatePage = lazy(() => import('./pages/LabCreatePage/LabCreatePage'));
const LabEditPage = lazy(() => import('./pages/LabEditPage/LabEditPage'));

// Разделы вне первого экрана (вход → главная → лабораторные) — отдельными чанками; заглушки в routes/RouteFallbacks
const ProgressPage = lazy(() => import('./pages/ProgressPage/ProgressPage'));
const StatementPage = lazy(() => import('./pages/StatementPage/StatementPage'));
const QuestionsPage = lazy(() => import('./pages/QuestionsPage/QuestionsPage'));
const QuestionCreatePage = lazy(() => import('./pages/QuestionCreatePage/QuestionCreatePage'));
const CalendarPage = lazy(() => import('./pages/CalendarPage/CalendarPage'));
const UsersPage = lazy(() => import('./pages/UsersPage/UsersPage'));
const UsersImportPage = lazy(() => import('./pages/UsersImportPage/UsersImportPage'));
const GroupsPage = lazy(() => import('./pages/GroupsPage/GroupsPage'));
const GroupDetailPage = lazy(() => import('./pages/GroupDetailPage/GroupDetailPage'));

const labCreateFallback = <LabWizardSkeleton />;
const labEditFallback = <LabWizardSkeleton />;

// CB-23: заглушка выбирает раскладку по ширине — на телефоне она совпадает с мобильной карточкой
const labDetailFallback = <LabDetailSkeleton />;

function DeviceGate({ children }: { children: ReactNode }) {
    const isDesktop = useIsDesktop();
    const { pathname } = useLocation();

    // CB-23: студенческие экраны лабораторных открыты на телефоне только студенту
    if (!isDesktop && !isMobileReady(pathname, localStorage.getItem('user_role'))) {
        return <DesktopOnlyScreen />;
    }

    return <>{children}</>;
}

function App() {
    return (
        <BrowserRouter>
            <DeviceGate>
                <Routes>
                    <Route path="/" element={<Navigate to="/dashboard" />} />
                    <Route path="/login" element={<LoginPage />} />
                    <Route path="/change-password" element={<ChangePasswordPage />} />
                    <Route path="/logout" element={<LogOut />} />
                    <Route path="/forgot-password" element={<Suspense fallback={<RecoveryPageFallback />}><ForgotPasswordPage /></Suspense>} />
                    <Route path="/reset-password" element={<Suspense fallback={<RecoveryPageFallback fields={2} />}><ResetPasswordPage /></Suspense>} />
                    <Route path="/confirm-email" element={<Suspense fallback={<RecoveryPageFallback fields={0} />}><ConfirmEmailPage /></Suspense>} />
                    <Route path="/unauthorized" element={<Suspense fallback={<ErrorPageFallback />}><Unauthorized /></Suspense>} />
                    <Route path="*" element={<Suspense fallback={<ErrorPageFallback />}><NotFound /></Suspense>} />

                    {/* Все защищённые страницы внутри AppLayout */}
                    <Route
                        element={
                            <ProtectedRoute allowedRoles={['student', 'teacher', 'admin']}>
                                <AppLayout />
                            </ProtectedRoute>
                        }
                    >
                        <Route path="/dashboard" element={<DashboardPage />} />

                        <Route path="/labs" element={
                            <ProtectedRoute allowedRoles={['student', 'teacher']}>
                                <LabsPage />
                            </ProtectedRoute>
                        } />

                        <Route path="/labs/create" element={
                            <ProtectedRoute allowedRoles={['teacher', 'admin']}>
                                <Suspense fallback={labCreateFallback}>
                                    <LabCreatePage />
                                </Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/labs/:labId" element={
                            <ProtectedRoute allowedRoles={['student', 'teacher', 'admin']}>
                                <Suspense fallback={labDetailFallback}>
                                    <LabDetailPage />
                                </Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/labs/:labId/edit" element={
                            <ProtectedRoute allowedRoles={['teacher', 'admin']}>
                                <Suspense fallback={labEditFallback}>
                                    <LabEditPage />
                                </Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/labs/:labId/report" element={
                            <ProtectedRoute allowedRoles={['student']}>
                                <Suspense fallback={<LabReportSkeleton />}>
                                    <LabReportPage />
                                </Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/teacher/reports" element={
                            <ProtectedRoute allowedRoles={['teacher', 'admin']}>
                                <Suspense fallback={<ReviewQueueSkeleton />}>
                                    <ReviewQueuePage />
                                </Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/teacher/reports/:reportId" element={
                            <ProtectedRoute allowedRoles={['teacher', 'admin']}>
                                <Suspense fallback={<TeacherReportSkeleton />}>
                                    <TeacherReportDetailPage />
                                </Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/progress" element={
                            <ProtectedRoute allowedRoles={['student']}>
                                <Suspense fallback={<ProgressFallback />}><ProgressPage /></Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/statement" element={
                            <ProtectedRoute allowedRoles={['student', 'teacher']}>
                                <Suspense fallback={<StatementFallback />}><StatementPage /></Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/analytics" element={
                            <ProtectedRoute allowedRoles={['teacher', 'admin']}>
                                <Suspense fallback={<AnalyticsPageFallback />}>
                                    <AnalyticsPage />
                                </Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/questions" element={
                            <ProtectedRoute allowedRoles={['student', 'teacher']}>
                                <Suspense fallback={<QuestionsFallback />}><QuestionsPage /></Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/questions/new" element={
                            <ProtectedRoute allowedRoles={['student']}>
                                <Suspense fallback={<QuestionFormFallback />}><QuestionCreatePage /></Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/questions/:questionId" element={
                            <ProtectedRoute allowedRoles={['student', 'teacher', 'admin']}>
                                <Suspense fallback={<QuestionDetailFallback />}><QuestionDetailPage /></Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/calendar" element={
                            <ProtectedRoute allowedRoles={['student', 'teacher', 'admin']}>
                                <Suspense fallback={<CalendarFallback />}><CalendarPage /></Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/users" element={
                            <ProtectedRoute allowedRoles={['admin']}>
                                <Suspense fallback={<UsersFallback />}><UsersPage /></Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/users/import" element={
                            <ProtectedRoute allowedRoles={['admin']}>
                                <Suspense fallback={<UsersFallback />}><UsersImportPage /></Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/groups" element={
                            <ProtectedRoute allowedRoles={['admin']}>
                                <Suspense fallback={<GroupsFallback />}><GroupsPage /></Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/groups/:groupId" element={
                            <ProtectedRoute allowedRoles={['admin']}>
                                <Suspense fallback={<GroupDetailFallback />}><GroupDetailPage /></Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/forum" element={
                            <ProtectedRoute allowedRoles={['student', 'teacher', 'admin']}>
                                <Suspense fallback={<div className="forum-page"><ForumListSkeleton /></div>}>
                                    <ForumPage />
                                </Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/forum/new" element={
                            <ProtectedRoute allowedRoles={['student', 'teacher', 'admin']}>
                                <Suspense fallback={<ForumCreateSkeleton />}>
                                    <ForumCreatePage />
                                </Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/forum/:topicId" element={
                            <ProtectedRoute allowedRoles={['student', 'teacher', 'admin']}>
                                <Suspense fallback={<ForumTopicSkeleton />}>
                                    <ForumTopicPage />
                                </Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/more" element={
                            <ProtectedRoute allowedRoles={['student']}>
                                <Suspense fallback={<MorePageFallback />}>
                                    <MorePage />
                                </Suspense>
                            </ProtectedRoute>
                        } />

                        <Route path="/profile" element={
                            <ProtectedRoute allowedRoles={['student', 'teacher', 'admin']}>
                                <Suspense fallback={<ProfilePageFallback />}>
                                    <ProfilePage />
                                </Suspense>
                            </ProtectedRoute>
                        } />

                    </Route>
                </Routes>
            </DeviceGate>
        </BrowserRouter>
    );
}

export default App;
