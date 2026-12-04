import axiosInstance from '../../utils/axiosInstance';

/** Группа преподавателя (GET /teacher/groups). */
export interface TeacherGroup {
    id: string;
    name: string;
    studentCount: number;
}

export interface GroupAnalyticsSummary {
    studentCount: number;
    laboratoryCount: number;
    maxPossiblePoints: number;
    averagePoints: number | null;
    completionPercent: number | null;
    examAllowedCount: number;
    lessonsAttended: number;
    totalLessons: number;
    /** Посещённые / плановые, %; null — плановых занятий нет. */
    attendancePercent: number | null;
    studentsWithAttendance: number;
}

export interface ScoreBucket {
    from: number;
    to: number;
    studentCount: number;
}

export interface WeeklyActivity {
    /** Понедельник недели, yyyy-mm-dd (UTC). */
    weekStart: string;
    submitted: number;
    accepted: number;
    revisionRequested: number;
    flagsSolved: number;
}

export interface LaboratoryAnalytics {
    laboratoryId: string;
    title: string;
    block: string;
    maxPoints: number;
    hasFlag: boolean;
    deadlineAtUtc: string | null;
    acceptedCount: number;
    submittedCount: number;
    completionPercent: number | null;
    averagePoints: number | null;
    revisionRequiredCount: number;
    revisionRoundCount: number;
    flagAttemptCount: number;
    averageFlagAttempts: number | null;
    flagSolvedCount: number;
    hintOpenCount: number;
    hintStudentCount: number;
}

export interface GroupAnalytics {
    groupId: string;
    groupName: string;
    from: string;
    to: string;
    summary: GroupAnalyticsSummary;
    distribution: ScoreBucket[];
    weekly: WeeklyActivity[];
    /** Сначала проблемные; не больше 100, полное число — summary.laboratoryCount. */
    laboratories: LaboratoryAnalytics[];
}

export async function fetchTeacherGroups(signal?: AbortSignal): Promise<TeacherGroup[]> {
    const response = await axiosInstance.get<TeacherGroup[]>('/public/api/v1/teacher/groups', { signal });
    return response.data;
}

export async function fetchGroupAnalytics(
    groupId: string,
    period: { from: string; to: string },
    signal?: AbortSignal,
): Promise<GroupAnalytics> {
    const response = await axiosInstance.get<GroupAnalytics>(
        `/public/api/v1/teacher/analytics/groups/${encodeURIComponent(groupId)}`,
        { params: { from: period.from, to: period.to }, signal },
    );
    return response.data;
}
