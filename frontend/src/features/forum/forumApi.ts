import axiosInstance from '../../utils/axiosInstance';

/** Роли авторов в ответах API (Domain/User/Enums/UserRole). */
export const AuthorRole = { Student: 0, Teacher: 1, Admin: 2, SuperAdmin: 3 } as const;
export type AuthorRole = typeof AuthorRole[keyof typeof AuthorRole];

export type ForumStatusFilter = 'All' | 'Open' | 'Solved';

export interface PagedResult<T> {
    items: T[];
    totalCount: number;
    page: number;
    pageSize: number;
}

export interface ForumTopicListItem {
    id: string;
    title: string;
    excerpt: string;
    authorFullName: string;
    authorRole: AuthorRole;
    isMine: boolean;
    laboratoryId: string | null;
    laboratoryTitle: string | null;
    isSolved: boolean;
    isHidden: boolean;
    replyCount: number;
    createdAtUtc: string;
    lastActivityAtUtc: string;
}

export interface ForumReply {
    id: string;
    authorFullName: string;
    authorRole: AuthorRole;
    isMine: boolean;
    body: string | null;
    isSpoiler: boolean;
    spoilerLocked: boolean;
    isHidden: boolean;
    isAccepted: boolean;
    createdAtUtc: string;
}

export interface ForumTopicDetail extends ForumTopicListItem {
    body: string;
    acceptedReplyId: string | null;
    spoilersUnlocked: boolean;
    canReply: boolean;
    canAccept: boolean;
    canModerate: boolean;
    acceptedReply: ForumReply | null;
}

export interface ForumLaboratoryOption {
    id: string;
    title: string;
}

export interface TopicQuery {
    search?: string;
    laboratoryId?: string;
    mine?: boolean;
    status?: ForumStatusFilter;
    page?: number;
    pageSize?: number;
}

/** Лимиты совпадают с ForumTextRules на сервере. */
export const FORUM_LIMITS = { titleMin: 3, titleMax: 200, bodyMax: 5000, searchMax: 100, pageSize: 20 } as const;

/** Похоже на флаг вида NEO{...}: то же правило, что ForumTextRules.LooksLikeFlag. */
export const looksLikeFlag = (text: string) => /[A-Za-z0-9_]{2,20}\{[^{}\s]{3,200}\}/.test(text);

const BASE = '/public/api/v1/forum';

export async function getTopics(query: TopicQuery, signal?: AbortSignal) {
    const params: Record<string, string> = {
        page: String(query.page ?? 1),
        pageSize: String(query.pageSize ?? FORUM_LIMITS.pageSize),
    };
    if (query.search) params.search = query.search;
    if (query.laboratoryId) params.laboratoryId = query.laboratoryId;
    if (query.mine) params.mine = 'true';
    if (query.status && query.status !== 'All') params.status = query.status;
    const { data } = await axiosInstance.get<PagedResult<ForumTopicListItem>>(`${BASE}/topics`, { params, signal });
    return data;
}

export async function getTopic(topicId: string, signal?: AbortSignal) {
    const { data } = await axiosInstance.get<ForumTopicDetail>(`${BASE}/topics/${encodeURIComponent(topicId)}`, { signal });
    return data;
}

export async function getReplies(topicId: string, page: number, signal?: AbortSignal) {
    const { data } = await axiosInstance.get<PagedResult<ForumReply>>(`${BASE}/topics/${encodeURIComponent(topicId)}/replies`, {
        params: { page: String(page), pageSize: String(FORUM_LIMITS.pageSize) },
        signal,
    });
    return data;
}

export async function createTopic(body: { title: string; body: string; laboratoryId: string | null }) {
    const { data } = await axiosInstance.post<{ id: string }>(`${BASE}/topics`, body);
    return data;
}

export async function createReply(topicId: string, body: { body: string; isSpoiler: boolean }) {
    const { data } = await axiosInstance.post<{ id: string }>(`${BASE}/topics/${encodeURIComponent(topicId)}/replies`, body);
    return data;
}

export const acceptReply = (topicId: string, replyId: string | null) =>
    axiosInstance.put(`${BASE}/topics/${encodeURIComponent(topicId)}/accepted-reply`, { replyId });

export const setTopicHidden = (topicId: string, hidden: boolean) =>
    axiosInstance.put(`${BASE}/topics/${encodeURIComponent(topicId)}/hidden`, { hidden });

export const deleteTopic = (topicId: string) => axiosInstance.delete(`${BASE}/topics/${encodeURIComponent(topicId)}`);

export const setReplyHidden = (replyId: string, hidden: boolean) =>
    axiosInstance.put(`${BASE}/replies/${encodeURIComponent(replyId)}/hidden`, { hidden });

export const deleteReply = (replyId: string) => axiosInstance.delete(`${BASE}/replies/${encodeURIComponent(replyId)}`);

export async function getLaboratoryOptions(signal?: AbortSignal) {
    const { data } = await axiosInstance.get<ForumLaboratoryOption[]>(`${BASE}/laboratories`, { signal });
    return data;
}
