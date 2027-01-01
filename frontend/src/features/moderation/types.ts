export type ReportSource = 'USER' | 'AI';
export type ReportTargetType = 'COURSE' | 'COMMENT';
export type ReportStatus =
  | 'PENDING'
  | 'ACCEPTED'
  | 'REJECTED'
  | 'RESOLVED_ACCEPTED'
  | 'RESOLVED_REJECTED';
export type EvidenceKind = 'TEXT_EXCERPT' | 'IMAGE_URL' | 'LINK';

export type SanctionType =
  | 'COURSE_HIDE'
  | 'COMMENT_DELETE'
  | 'ACCOUNT_LOCK_TEMPORARY'
  | 'ACCOUNT_LOCK_PERMANENT'
  | 'COURSE_PERMANENT_DELETE';

export type SanctionTargetType = 'COURSE' | 'COMMENT' | 'ACCOUNT';
export type SanctionStatus = 'ACTIVE' | 'LIFTED' | 'EXPIRED';
export type LiftKind = 'MANUAL' | 'AUTO_EXPIRED';

export type AuditActorType = 'ADMIN' | 'SYSTEM';
export type AuditAction =
  | 'REPORT_CREATE'
  | 'REPORT_RESOLVE'
  | 'REPORTACCEPTED'
  | 'REPORTREJECTED'
  | 'SANCTION_APPLY'
  | 'SANCTION_LIFT'
  | 'SANCTIONLIFTED'
  | 'COURSE_HIDE'
  | 'COURSEHIDDEN'
  | 'COURSERESTORED'
  | 'COURSEPERMANENTLYDELETED'
  | 'COMMENT_DELETE'
  | 'COMMENTDELETED'
  | 'ACCOUNT_LOCK'
  | 'ACCOUNTLOCKEDTEMPORARY'
  | 'ACCOUNTLOCKEDPERMANENT'
  | 'ACCOUNT_UNLOCK'
  | (string & {});

export type AuditObjectType = 'REPORT' | 'SANCTION' | 'COURSE' | 'COMMENT' | 'USER' | 'USER_ACCOUNT' | (string & {});

export interface ReportEvidenceDto {
  id: string;
  kind: EvidenceKind;
  content: string;
}

export interface ReportDto {
  id: string;
  reportNumber?: string;
  source: ReportSource;
  targetType: ReportTargetType;
  targetId: string;
  targetCourseId?: string;
  reason?: string;
  reasonCode?: string;
  description?: string | null;
  targetSnapshot?: string | null;
  aiScore?: number | null;
  status: ReportStatus;
  reporter?: {
    id: string;
    email?: string | null;
    displayName?: string | null;
    avatarUrl?: string | null;
  } | null;
  targetOwner?: {
    id: string;
    email?: string | null;
    displayName?: string | null;
    avatarUrl?: string | null;
  } | null;
  reporterUserId?: string | null;
  reporterName?: string | null;
  reporterEmail?: string | null;
  resolutionNote?: string | null;
  resolutionReason?: string | null;
  resolverUserId?: string | null;
  resolvedAt?: string | null;
  createdAt: string;
  evidences?: ReportEvidenceDto[];
  evidence?: ReportEvidenceDto[];
}

export interface ReportTargetContentDto {
  targetType: string;
  targetId: string;
  contentSnapshot: string;
  metadata?: Record<string, unknown> | null;
}

export interface SanctionDto {
  id: string;
  reportId?: string | null;
  type: SanctionType;
  targetType: SanctionTargetType;
  targetId: string;
  reason: string;
  durationHours?: number | null;
  expiresAt?: string | null;
  status: SanctionStatus;
  appliedByUserId: string;
  appliedAt: string;
  liftedAt?: string | null;
  liftedByUserId?: string | null;
  liftReason?: string | null;
  liftKind?: LiftKind | null;
}

export interface AuditLogDto {
  id: string;
  occurredAt: string;
  actorType: AuditActorType;
  actorUserId?: string | null;
  actorName?: string | null;
  action: AuditAction;
  objectType: AuditObjectType;
  objectId: string;
  objectLabel?: string | null;
  ipAddress?: string | null;
  reason?: string | null;
  note?: string | null;
  details?: string | null;
  reportId?: string | null;
  sanctionId?: string | null;
  metadata?: Record<string, unknown> | null;
}

export interface ModerationDashboardDto {
  pendingReportsCount?: number;
  pendingReports?: number;
  pendingAiFlagsCount?: number;
  pendingCourseReviewsCount?: number;
  pendingCourseReviews?: number;
  activeSanctionsCount?: number;
  lockedUsersCount?: number;
  lockedUsers?: Array<{
    id?: string;
    targetId?: string;
    subjectUserId?: string;
    type?: string;
    reason?: string;
    appliedAt?: string;
    expiresAt?: string | null;
  }>;
  hiddenCoursesCount?: number;
  hiddenCourses?: Array<{
    id?: string;
    targetId?: string;
    subjectUserId?: string;
    type?: string;
    reason?: string;
    appliedAt?: string;
    expiresAt?: string | null;
  }>;
  recentAuditLogs?: AuditLogDto[];
}

export interface CourseReviewQueueItemDto {
  courseId: string;
  name: string;
  description?: string | null;
  accessMode: string;
  publishStatus: 'PENDING_APPROVAL' | 'PUBLISHED' | 'REJECTED';
  owner: {
    id: string;
    displayName: string;
    avatarUrl?: string | null;
  };
  submittedForReviewAt?: string | null;
  rejectionReason?: string | null;
}

export interface PagedListResponse<T> {
  items: T[];
  totalCount?: number;
  page?: number;
  pageSize?: number;
  totalPages?: number;
  meta?: {
    page: number;
    pageSize: number;
    total: number;
    totalPages: number;
  };
}

export interface CreateReportRequest {
  targetType: ReportTargetType;
  targetId: string;
  reason: string;
  description?: string;
  evidenceUrls?: string[];
}

export interface SanctionRequestItem {
  sanctionType: SanctionType;
  targetId: string;
  reason: string;
  expiresAt?: string | null;
  confirm?: boolean;
  type?: SanctionType;
  targetType?: SanctionTargetType;
  durationDays?: number;
  durationHours?: number;
}

export interface ResolveReportRequest {
  decision: 'ACCEPTED' | 'REJECTED';
  reason: string;
  sanctions?: SanctionRequestItem[];
  confirmPermanentDelete?: boolean;
  resolution?: 'ACCEPTED' | 'REJECTED';
  note?: string;
}

export interface DirectSanctionRequest {
  type: SanctionType;
  targetType: SanctionTargetType;
  targetId: string;
  reason: string;
  durationDays?: number;
  durationHours?: number;
}

export interface LiftSanctionRequest {
  reason: string;
}
