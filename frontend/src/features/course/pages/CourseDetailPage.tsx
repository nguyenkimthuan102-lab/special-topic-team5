import { useState } from 'react';
import { useParams, Link, useNavigate } from 'react-router-dom';
import {
  Users,
  Star,
  Heart,
  BookOpen,
  Edit,
  Settings,
  CheckCircle2,
  Clock,
  ArrowRight,
  LogOut,
  MailQuestion,
  Layers,
  Flame,
  Bookmark,
  ChevronRight,
  ChevronDown,
  ChevronUp,
  Flag,
  MessageSquare,
  CornerDownRight,
  Send,
  Lock,
} from 'lucide-react';
import { useAuth } from '@/shared/hooks';
import {
  Button,
  Dialog,
  DialogContent,
  DialogHeader,
  DialogTitle,
  DialogDescription,
  DialogFooter,
  ErrorState,
  Skeleton,
  useToast,
} from '@/shared/ui';
import {
  useCourseQuery,
  useCourseOverviewQuery,
  useNominationSummaryQuery,
  useEnrollMutation,
  useLeaveCourseMutation,
  useAcceptInvitationMutation,
  useNominateCourseMutation,
  useWithdrawNominationMutation,
} from '../api/courseApi';
import {
  useSearchCoursesQuery,
  useRelatedCoursesQuery,
} from '@/features/discovery/api/discoveryApi';
import {
  useCourseReviews,
  useCourseReviewSummary,
  useUpsertReview,
} from '@/features/assessment/api/assessmentApi';
import { useCommentsSummaryQuery } from '@/features/learning/api/commentsApi';
import {
  useMyBookmarksQuery,
  useSetBookmarkMutation,
  useRemoveBookmarkMutation,
} from '@/features/learning/api/learningApi';
import { CommentSection } from '@/features/learning/components/CommentSection';
import { useChaptersQuery } from '@/features/content';
import { ReportModal } from '@/features/moderation';
import defaultCourseCover from '@/assets/courses';

function getInitials(name?: string | null): string {
  const parts = (name || '').trim().split(/\s+/).filter(Boolean);
  if (parts.length === 0) return 'HV';
  if (parts.length === 1) return parts[0]!.slice(0, 2).toUpperCase();
  return `${parts[0]![0] ?? ''}${parts[parts.length - 1]![0] ?? ''}`.toUpperCase();
}

function formatDateVi(isoDate?: string | null): string {
  if (!isoDate) return '';
  const d = new Date(isoDate);
  if (Number.isNaN(d.getTime())) return '';
  return d.toLocaleDateString('vi-VN', {
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
  });
}

function getStarLabel(rating: number): string {
  const labels: Record<number, string> = {
    5: '5 sao - Tuyệt vời',
    4.5: '4,5 sao - Rất hài lòng',
    4: '4 sao - Rất tốt',
    3.5: '3,5 sao - Khá tốt',
    3: '3 sao - Bình thường',
    2.5: '2,5 sao - Tạm ổn',
    2: '2 sao - Tạm được',
    1.5: '1,5 sao - Chưa hài lòng',
    1: '1 sao - Cần cải thiện',
    0.5: '0,5 sao - Rất thất vọng',
  };
  return labels[rating] || `${rating.toString().replace('.', ',')} sao`;
}

function RatingStarsDisplay({ rating }: { rating: number }) {
  return (
    <div className="flex items-center gap-0.5 text-amber-500">
      {[1, 2, 3, 4, 5].map((s) => {
        let fillWidth = '0%';
        if (rating >= s) {
          fillWidth = '100%';
        } else if (rating >= s - 0.5) {
          fillWidth = '50%';
        }

        return (
          <div key={s} className="relative inline-flex items-center justify-center w-3.5 h-3.5">
            {/* Background empty star */}
            <Star className="h-3.5 w-3.5 text-muted-foreground/30 pointer-events-none" />

            {/* Foreground filled amber star, clipped cleanly */}
            {fillWidth !== '0%' && (
              <div
                className="absolute top-0 left-0 h-3.5 overflow-hidden pointer-events-none"
                style={{ width: fillWidth === '100%' ? '14px' : '7px' }}
              >
                <Star className="h-3.5 w-3.5 min-w-[14px] max-w-none fill-current pointer-events-none shrink-0" />
              </div>
            )}
          </div>
        );
      })}
    </div>
  );
}

interface StarRatingInputProps {
  value: number;
  onChange: (val: number) => void;
  hoverValue: number;
  onHoverChange: (val: number) => void;
}

function StarRatingInput({
  value,
  onChange,
  hoverValue,
  onHoverChange,
}: StarRatingInputProps) {
  const currentRating = hoverValue > 0 ? hoverValue : value;

  const handleMouseMove = (starIndex: number, e: React.MouseEvent<HTMLButtonElement>) => {
    const rect = e.currentTarget.getBoundingClientRect();
    const isLeftHalf = e.clientX - rect.left < rect.width / 2;
    onHoverChange(isLeftHalf ? starIndex - 0.5 : starIndex);
  };

  const handleClick = (starIndex: number, e: React.MouseEvent<HTMLButtonElement>) => {
    const rect = e.currentTarget.getBoundingClientRect();
    const isLeftHalf = e.clientX - rect.left < rect.width / 2;
    onChange(isLeftHalf ? starIndex - 0.5 : starIndex);
  };

  return (
    <div
      className="flex items-center gap-2.5"
      onMouseLeave={() => onHoverChange(0)}
    >
      <div className="flex items-center gap-1">
        {[1, 2, 3, 4, 5].map((starIndex) => {
          let fillWidth = '0%';
          if (currentRating >= starIndex) {
            fillWidth = '100%';
          } else if (currentRating >= starIndex - 0.5) {
            fillWidth = '50%';
          }

          return (
            <button
              key={starIndex}
              type="button"
              onClick={(e) => handleClick(starIndex, e)}
              onMouseMove={(e) => handleMouseMove(starIndex, e)}
              className="relative w-6 h-6 p-0 flex items-center justify-center focus:outline-none cursor-pointer select-none"
              aria-label={`${starIndex} sao`}
            >
              {/* Background empty star - static, fixed position, zero motion */}
              <Star className="w-5 h-5 text-muted-foreground/30 pointer-events-none" />

              {/* Foreground filled amber star, clipped cleanly without scaling or shifting */}
              <div
                className="absolute top-0.5 left-0.5 h-5 overflow-hidden pointer-events-none"
                style={{ width: fillWidth === '100%' ? '20px' : fillWidth === '50%' ? '10px' : '0px' }}
              >
                <Star className="w-5 h-5 min-w-[20px] max-w-none text-amber-500 fill-amber-500 shrink-0" />
              </div>
            </button>
          );
        })}
      </div>
      <span className="text-xs font-semibold text-amber-500 min-w-[130px]">
        {getStarLabel(currentRating)}
      </span>
    </div>
  );
}

export function CourseDetailPage() {
  const { courseId } = useParams<{ courseId: string }>();
  const navigate = useNavigate();
  const { user: currentUser } = useAuth();
  const { pushToast } = useToast();

  const [activeTab, setActiveTab] = useState<'overview' | 'chapters' | 'comments' | 'reviews'>('overview');
  const [isLeaveDialogOpen, setIsLeaveDialogOpen] = useState(false);
  const [isDescriptionExpanded, setIsDescriptionExpanded] = useState(false);
  const [isReportModalOpen, setIsReportModalOpen] = useState(false);

  // Reviews submission state
  const [reviewRating, setReviewRating] = useState<number>(5);
  const [reviewHover, setReviewHover] = useState<number>(0);
  const [reviewContent, setReviewContent] = useState<string>('');

  const {
    data: course,
    isLoading,
    isError,
    error,
    refetch,
  } = useCourseQuery(courseId || '');

  const { data: allChapters = [], isLoading: isChaptersLoading } = useChaptersQuery(courseId || '');
  const { data: overviewData } = useCourseOverviewQuery(courseId || '');
  const { data: nominationSummary } = useNominationSummaryQuery(courseId || '');
  const { data: reviewSummary } = useCourseReviewSummary(courseId || '');
  const { data: reviewsResponse } = useCourseReviews(courseId || '', { page: 1, pageSize: 20 });
  const { data: commentsSummary } = useCommentsSummaryQuery(courseId || '');
  const { data: authorSearchData } = useSearchCoursesQuery(
    { ownerId: course?.owner?.id, page: 1, pageSize: 5 },
    Boolean(course?.owner?.id)
  );
  const { data: relatedCourses = [] } = useRelatedCoursesQuery(courseId || '', 4);
  const { data: myBookmarks = [] } = useMyBookmarksQuery(Boolean(currentUser));

  const enrollMutation = useEnrollMutation(courseId || '');
  const leaveMutation = useLeaveCourseMutation(courseId || '');
  const acceptInvitationMutation = useAcceptInvitationMutation();
  const nominateMutation = useNominateCourseMutation(courseId || '');
  const withdrawNominationMutation = useWithdrawNominationMutation(courseId || '');
  const upsertReviewMutation = useUpsertReview(courseId || '');
  const setBookmarkMutation = useSetBookmarkMutation(courseId || '');
  const removeBookmarkMutation = useRemoveBookmarkMutation(courseId || '');

  const isBookmarked = myBookmarks.some((b) => b.courseId === courseId);

  const handleEnroll = async () => {
    if (!currentUser) {
      navigate(`/login?next=/courses/${courseId}`);
      return;
    }

    try {
      const res = await enrollMutation.mutateAsync();
      if (res.status === 'ACTIVE') {
        pushToast({
          title: 'Ghi danh thành công!',
          description: 'Chào mừng bạn đến với khóa học.',
          tone: 'success',
        });
      } else if (res.status === 'PENDING_APPROVAL') {
        pushToast({
          title: 'Đã gửi yêu cầu tham gia',
          description: 'Yêu cầu của bạn đang chờ giảng viên phê duyệt.',
          tone: 'default',
        });
      }
    } catch (err) {
      const errorObj = err as { detail?: string; message?: string };
      pushToast({
        title: 'Không thể ghi danh',
        description: errorObj?.detail || errorObj?.message || 'Có lỗi xảy ra khi ghi danh.',
        tone: 'error',
      });
    }
  };

  const handleLeaveCourse = async () => {
    try {
      await leaveMutation.mutateAsync();
      setIsLeaveDialogOpen(false);
      pushToast({
        title: 'Đã rời khóa học',
        description: 'Bạn đã hủy ghi danh khỏi khóa học này.',
        tone: 'default',
      });
    } catch (err) {
      const errorObj = err as { detail?: string; message?: string };
      pushToast({
        title: 'Không thể rời khóa học',
        description: errorObj?.detail || errorObj?.message || 'Có lỗi xảy ra khi thực hiện.',
        tone: 'error',
      });
    }
  };

  const handleAcceptInvitation = async () => {
    if (!courseId) return;
    try {
      await acceptInvitationMutation.mutateAsync(courseId);
      pushToast({
        title: 'Chấp nhận lời mời thành công!',
        description: 'Bạn đã chính thức trở thành học viên của khóa học.',
        tone: 'success',
      });
    } catch (err) {
      const errorObj = err as { detail?: string; message?: string };
      pushToast({
        title: 'Không thể chấp nhận lời mời',
        description: errorObj?.detail || errorObj?.message || 'Có lỗi xảy ra.',
        tone: 'error',
      });
    }
  };

  const handleToggleNominate = async () => {
    if (!currentUser) {
      navigate(`/login?next=/courses/${courseId}`);
      return;
    }

    try {
      if (course?.viewer?.hasNominated) {
        await withdrawNominationMutation.mutateAsync();
        pushToast({
          title: 'Đã rút đề cử',
          description: 'Bạn đã hủy đề cử khóa học này.',
          tone: 'default',
        });
      } else {
        await nominateMutation.mutateAsync();
        pushToast({
          title: 'Đã đề cử khóa học!',
          description: 'Cảm ơn bạn đã đề cử khóa học này lên bảng xếp hạng cộng đồng.',
          tone: 'success',
        });
      }
    } catch (err) {
      const errorObj = err as { detail?: string; message?: string };
      pushToast({
        title: 'Thao tác thất bại',
        description: errorObj?.detail || errorObj?.message || 'Không thể cập nhật đề cử.',
        tone: 'error',
      });
    }
  };

  const handleSubmitReview = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!currentUser) {
      navigate(`/login?next=/courses/${courseId}`);
      return;
    }
    if (!reviewContent.trim()) {
      pushToast({
        title: 'Vui lòng nhập nội dung đánh giá',
        tone: 'warning',
      });
      return;
    }

    try {
      await upsertReviewMutation.mutateAsync({
        rating: Math.max(1, Math.min(5, Math.round(reviewRating))),
        commentText: reviewContent.trim(),
      });
      setReviewContent('');
      pushToast({
        title: 'Gửi đánh giá thành công!',
        description: 'Cảm ơn bạn đã để lại nhận xét cho khóa học.',
        tone: 'success',
      });
    } catch (err) {
      const errorObj = err as { detail?: string; message?: string };
      pushToast({
        title: 'Không thể gửi đánh giá',
        description: errorObj?.detail || errorObj?.message || 'Vui lòng thử lại sau.',
        tone: 'error',
      });
    }
  };

  const handleToggleBookmark = async (defaultChapterId?: string) => {
    if (!currentUser) {
      navigate(`/login?next=/courses/${courseId}`);
      return;
    }

    try {
      if (isBookmarked) {
        await removeBookmarkMutation.mutateAsync();
        pushToast({
          title: 'Đã bỏ lưu khóa học',
          tone: 'default',
        });
      } else {
        if (!defaultChapterId) {
          pushToast({
            title: 'Khóa học chưa có chương để đánh dấu',
            tone: 'warning',
          });
          return;
        }
        await setBookmarkMutation.mutateAsync(defaultChapterId);
        pushToast({
          title: 'Đã lưu khóa học',
          tone: 'success',
        });
      }
    } catch (err) {
      const errorObj = err as { detail?: string; message?: string };
      pushToast({
        title: 'Thao tác thất bại',
        description: errorObj?.detail || errorObj?.message || 'Không thể cập nhật dấu trang.',
        tone: 'error',
      });
    }
  };

  if (isLoading) {
    return (
      <div className="mx-auto max-w-[1240px] px-4 py-8 sm:px-6 space-y-8">
        <Skeleton className="h-96 w-full rounded-2xl" />
        <div className="space-y-4">
          <Skeleton className="h-12 w-96 rounded-xl" />
          <Skeleton className="h-64 w-full rounded-2xl" />
        </div>
      </div>
    );
  }

  if (isError || !course) {
    return (
      <div className="mx-auto max-w-[1240px] px-4 py-12 sm:px-6">
        <ErrorState
          title="Không tìm thấy khóa học"
          error={error}
          onRetry={() => refetch()}
        />
      </div>
    );
  }

  const viewer = course.viewer || {};
  const isOwner = viewer.isOwner || (currentUser && currentUser.id === course.owner?.id);
  const chapters = allChapters.filter((c) => isOwner || c.status === 'PUBLISHED');
  const enrollmentStatus = viewer.enrollmentStatus;
  const isEnrolledActive = enrollmentStatus === 'ACTIVE';
  const isPendingApproval = enrollmentStatus === 'PENDING_APPROVAL';
  const isInvited = enrollmentStatus === 'INVITED';

  // Real metadata derived from backend DTOs
  const courseTitle = course.name || '';
  const authorName = course.owner?.displayName || 'Tác giả';
  const learnerCount = overviewData?.stats?.activeLearners ?? overviewData?.ranking?.byStudents?.classSize ?? 0;
  const learnerCountText = learnerCount.toLocaleString('vi-VN');
  const chapterCount = chapters.length;

  const reviewsList = reviewsResponse?.items ?? [];
  const reviewCount =
    reviewSummary?.reviewCount ??
    reviewSummary?.totalReviews ??
    reviewsResponse?.count ??
    course.ratingCount ??
    0;
  const avgRatingValue =
    reviewSummary?.avgRating ??
    reviewSummary?.averageRating ??
    reviewsResponse?.avg ??
    course.ratingAvg ??
    null;
  const ratingAvgText =
    avgRatingValue !== null && avgRatingValue > 0
      ? avgRatingValue.toFixed(1).replace('.', ',')
      : '0,0';
  const ratingDistribution = reviewSummary?.ratingDistribution ?? {};

  const nominationCount =
    nominationSummary?.nominationCount ??
    overviewData?.ranking?.byRecommendations?.totalRecommendations ??
    0;
  const totalCommentsCount =
    commentsSummary?.totalComments ??
    overviewData?.stats?.totalComments ??
    0;

  const authorCourses = (authorSearchData?.items ?? []).filter((c) => c.id !== courseId);
  const updatedDateText = formatDateVi(course.updatedAt);
  const courseTags = course.tags ?? [];



  return (
    <div className="mx-auto max-w-[1240px] px-4 py-6 sm:px-6 space-y-8 text-foreground selection:bg-primary/20 pb-20">
      {/* 1. Top Hero Card (2-column layout in elevated dark container, NO Video Preview button, NO breadcrumb) */}
      <section
        aria-label="Thông tin giới thiệu khóa học"
        className="rounded-2xl border border-border/60 bg-card p-6 lg:p-8 shadow-sm dark:bg-[#13141f] dark:border-[#26283b]"
      >
        <div className="grid grid-cols-1 lg:grid-cols-12 gap-8 items-center">
          {/* Left Column: 16:9 Thumbnail without video preview button */}
          <div className="lg:col-span-5">
            <div className="relative aspect-video w-full rounded-xl overflow-hidden border border-border/50 bg-black/40 shadow-inner group">
              <img
                src={course.coverUrl || defaultCourseCover}
                alt={courseTitle}
                className="h-full w-full object-cover transition-transform duration-500 group-hover:scale-105"
              />
              <div className="absolute inset-0 bg-gradient-to-t from-black/80 via-black/20 to-black/40" />

              {/* Top-left: "Chi tiết khóa học" badge */}
              <div className="absolute top-3.5 left-3.5 flex items-center gap-1.5 px-3 py-1 rounded-full bg-black/70 backdrop-blur-md border border-white/10 text-white text-[11px] font-semibold shadow-sm">
                <span className="h-2 w-2 rounded-full bg-emerald-400 animate-pulse" />
                <span>Chi tiết khóa học</span>
              </div>

              {/* Bottom-right: Watermark */}
              <div className="absolute bottom-3.5 right-3.5 text-[10px] font-mono tracking-wider text-white/60 select-none">
                BrainMemo LMS
              </div>
            </div>
          </div>

          {/* Right Column: Title, Author, Badges, Metrics & CTA */}
          <div className="lg:col-span-7 space-y-4">
            {/* Title */}
            <h1 className="font-serif text-2xl sm:text-3xl lg:text-4xl font-bold tracking-tight text-foreground leading-tight">
              {courseTitle}
            </h1>

            {/* Author Row */}
            <div className="flex items-center gap-2.5">
              <div className="h-8 w-8 rounded-full overflow-hidden border border-border/80 bg-muted flex items-center justify-center font-bold text-xs text-primary">
                {course.owner?.avatarUrl ? (
                  <img
                    src={course.owner.avatarUrl}
                    alt={authorName}
                    className="h-full w-full object-cover"
                  />
                ) : (
                  getInitials(authorName)
                )}
              </div>
              {course.owner?.id ? (
                <Link
                  to={`/users/${course.owner.id}`}
                  className="text-sm font-semibold text-foreground hover:text-brand-orange transition-colors"
                >
                  {authorName}
                </Link>
              ) : (
                <span className="text-sm font-semibold text-foreground">{authorName}</span>
              )}
              <CheckCircle2 className="h-4 w-4 text-emerald-500 fill-emerald-500/20" aria-label="Đã xác minh" />
            </div>

            {/* Status & Category Badges Row */}
            <div className="flex flex-wrap items-center gap-2 pt-0.5">
              {course.status === 'COMPLETED' ? (
                <span className="inline-flex items-center gap-1.5 px-3 py-0.5 rounded-full text-xs font-semibold bg-emerald-500/15 text-emerald-500 border border-emerald-500/30">
                  <span className="h-1.5 w-1.5 rounded-full bg-emerald-500" />
                  <span>Đã hoàn thành</span>
                </span>
              ) : course.status === 'PAUSED' ? (
                <span className="inline-flex items-center gap-1.5 px-3 py-0.5 rounded-full text-xs font-semibold bg-amber-500/15 text-amber-500 border border-amber-500/30">
                  <span className="h-1.5 w-1.5 rounded-full bg-amber-500" />
                  <span>Tạm dừng</span>
                </span>
              ) : (
                <span className="inline-flex items-center gap-1.5 px-3 py-0.5 rounded-full text-xs font-semibold bg-orange-500/15 text-orange-500 border border-orange-500/30">
                  <span className="h-1.5 w-1.5 rounded-full bg-orange-500" />
                  <span>Đang cập nhật</span>
                </span>
              )}

              {/* Access Mode Badge */}
              {course.accessMode === 'ONLY_ME' ? (
                <span className="inline-flex items-center gap-1.5 px-3 py-0.5 rounded-full text-xs font-semibold bg-rose-500/15 text-rose-500 border border-rose-500/30">
                  <span className="h-1.5 w-1.5 rounded-full bg-rose-500" />
                  <span>Chỉ mình tôi</span>
                  <span className="text-[10px] opacity-75 font-normal">(Only Me)</span>
                </span>
              ) : course.accessMode === 'PRIVATE' ? (
                <span className="inline-flex items-center gap-1.5 px-3 py-0.5 rounded-full text-xs font-semibold bg-amber-500/15 text-amber-500 border border-amber-500/30">
                  <span className="h-1.5 w-1.5 rounded-full bg-amber-500" />
                  <span>Riêng tư</span>
                  <span className="text-[10px] opacity-75 font-normal">(Private)</span>
                </span>
              ) : (
                <span className="inline-flex items-center gap-1.5 px-3 py-0.5 rounded-full text-xs font-semibold bg-emerald-500/15 text-emerald-500 border border-emerald-500/30">
                  <span className="h-1.5 w-1.5 rounded-full bg-emerald-500" />
                  <span>Công khai</span>
                  <span className="text-[10px] opacity-75 font-normal">(Public)</span>
                </span>
              )}

              {/* Tags */}
              {courseTags.map((tag) => (
                <Link
                  key={tag}
                  to={`/courses?tag=${encodeURIComponent(tag)}`}
                  className="px-2.5 py-0.5 rounded-full text-xs font-medium border border-border/70 text-muted-foreground bg-secondary/30 hover:text-foreground transition-colors"
                >
                  # {tag}
                </Link>
              ))}
            </div>

            {/* Key Metrics Strip (4 columns: Học viên, Chương học, Đánh giá, Đề cử) */}
            <div className="grid grid-cols-2 sm:grid-cols-4 gap-3 py-2 border-y border-border/40">
              <div className="flex items-center gap-2.5">
                <div className="p-2 rounded-lg bg-secondary/60 text-muted-foreground">
                  <Users className="h-4 w-4" />
                </div>
                <div>
                  <p className="text-base font-bold text-foreground leading-none">{learnerCountText}</p>
                  <p className="text-[11px] text-muted-foreground mt-1">Học viên</p>
                </div>
              </div>

              <div className="flex items-center gap-2.5">
                <div className="p-2 rounded-lg bg-secondary/60 text-muted-foreground">
                  <Layers className="h-4 w-4" />
                </div>
                <div>
                  <p className="text-base font-bold text-foreground leading-none">{chapterCount}</p>
                  <p className="text-[11px] text-muted-foreground mt-1">Chương học</p>
                </div>
              </div>

              <div className="flex items-center gap-2.5">
                <div className="p-2 rounded-lg bg-amber-500/10 text-amber-500">
                  <Star className="h-4 w-4 fill-current" />
                </div>
                <div>
                  <p className="text-base font-bold text-foreground leading-none">
                    {ratingAvgText} <span className="text-xs font-normal text-muted-foreground">({reviewCount})</span>
                  </p>
                  <p className="text-[11px] text-muted-foreground mt-1">Đánh giá</p>
                </div>
              </div>

              <div className="flex items-center gap-2.5">
                <div className="p-2 rounded-lg bg-orange-500/10 text-orange-500">
                  <Flame className="h-4 w-4 fill-current" />
                </div>
                <div>
                  <p className="text-base font-bold text-foreground leading-none">{nominationCount}</p>
                  <p className="text-[11px] text-muted-foreground mt-1">Đề cử</p>
                </div>
              </div>
            </div>

            {/* Last Updated line */}
            {updatedDateText && (
              <div className="flex items-center gap-2 text-xs text-muted-foreground">
                <Clock className="h-3.5 w-3.5" />
                <span>Cập nhật lần cuối: {updatedDateText}</span>
              </div>
            )}

            {/* CTA Buttons Row */}
            <div className="flex flex-wrap items-center gap-3 pt-1">
              {isOwner ? (
                <div className="w-full space-y-3">
                  <div className="p-3 rounded-xl bg-primary/10 border border-primary/25 text-xs text-primary font-medium flex items-center gap-2">
                    <CheckCircle2 className="h-4 w-4 shrink-0" />
                    <span>Bạn là chủ biên soạn khóa học này.</span>
                  </div>
                  <div className="flex flex-wrap items-center gap-3">
                    <Button asChild size="pill" className="bg-[#f97316] hover:bg-[#ea580c] text-white font-semibold">
                      <Link to={`/courses/${courseId}/edit`}>
                        <Edit className="h-4 w-4 mr-2" />
                        Chỉnh sửa khóa học
                      </Link>
                    </Button>
                    <Button asChild size="pill" variant="outline">
                      <Link to={`/courses/${courseId}/manage`}>
                        <Settings className="h-4 w-4 mr-2" />
                        Bảng quản lý khóa học
                      </Link>
                    </Button>
                    <Button asChild size="pill" variant="ghost">
                      <Link to={`/courses/${courseId}/learn`}>
                        <BookOpen className="h-4 w-4 mr-2" />
                        Vào học ngay
                      </Link>
                    </Button>
                  </div>
                </div>
              ) : isEnrolledActive ? (
                <div className="flex flex-wrap items-center gap-3">
                  <Button asChild size="pill" className="bg-[#f97316] hover:bg-[#ea580c] text-white font-semibold px-8">
                    <Link to={`/courses/${courseId}/learn`}>
                      <BookOpen className="h-4 w-4 mr-2" />
                      Tiếp tục học ngay
                    </Link>
                  </Button>
                  <Button
                    type="button"
                    variant="outline"
                    size="pill"
                    onClick={() => setIsLeaveDialogOpen(true)}
                    className="text-muted-foreground hover:text-destructive"
                  >
                    <LogOut className="h-4 w-4 mr-1.5" />
                    Rời khóa học
                  </Button>
                  <Button
                    type="button"
                    variant="outline"
                    size="pill"
                    onClick={handleToggleNominate}
                    className={viewer.hasNominated ? 'text-orange-500 border-orange-500/40 bg-orange-500/10' : ''}
                  >
                    <Heart className={`h-4 w-4 mr-1.5 ${viewer.hasNominated ? 'fill-current' : ''}`} />
                    <span>Đề cử ({nominationCount})</span>
                  </Button>
                </div>
              ) : isInvited ? (
                <div className="flex flex-wrap items-center gap-3">
                  <Button
                    type="button"
                    size="pill"
                    onClick={handleAcceptInvitation}
                    disabled={acceptInvitationMutation.isPending}
                    className="bg-[#f97316] hover:bg-[#ea580c] text-white font-semibold px-8 py-2.5 shadow-md text-sm flex items-center gap-2"
                  >
                    <MailQuestion className="h-4 w-4" />
                    <span>{acceptInvitationMutation.isPending ? 'Đang chấp nhận...' : 'Chấp nhận lời mời'}</span>
                  </Button>
                </div>
              ) : (
                <div className="flex flex-wrap items-center gap-3">
                  <Button
                    type="button"
                    size="pill"
                    onClick={handleEnroll}
                    disabled={enrollMutation.isPending || isPendingApproval}
                    className="bg-[#f97316] hover:bg-[#ea580c] text-white font-semibold px-8 py-2.5 shadow-md text-sm flex items-center gap-2"
                  >
                    <ArrowRight className="h-4 w-4" />
                    <span>{isPendingApproval ? 'Đang chờ phê duyệt' : 'Tham gia khóa học'}</span>
                  </Button>

                  <Button
                    type="button"
                    variant="outline"
                    size="pill"
                    onClick={handleToggleNominate}
                    disabled={nominateMutation.isPending || withdrawNominationMutation.isPending}
                    className={`border-border/70 text-foreground text-sm font-medium ${
                      viewer.hasNominated ? 'text-orange-500 border-orange-500/40 bg-orange-500/10' : ''
                    }`}
                  >
                    <Heart className={`h-4 w-4 mr-1.5 ${viewer.hasNominated ? 'fill-current text-orange-500' : ''}`} />
                    <span>Đề cử ({nominationCount})</span>
                  </Button>

                  <Button
                    type="button"
                    variant="outline"
                    size="icon"
                    onClick={() => handleToggleBookmark(chapters[0]?.id)}
                    disabled={setBookmarkMutation.isPending || removeBookmarkMutation.isPending}
                    className={`rounded-full border-border/70 ${isBookmarked ? 'text-primary bg-primary/10' : 'text-muted-foreground'}`}
                    title="Lưu khóa học"
                    aria-label="Lưu khóa học"
                  >
                    <Bookmark className={`h-4 w-4 ${isBookmarked ? 'fill-current' : ''}`} />
                  </Button>
                  <Button
                    type="button"
                    variant="outline"
                    size="icon"
                    onClick={() => setIsReportModalOpen(true)}
                    className="rounded-full border-border/70 text-muted-foreground hover:text-destructive"
                    title="Báo cáo khóa học vi phạm"
                    aria-label="Báo cáo khóa học vi phạm"
                  >
                    <Flag className="h-4 w-4" />
                  </Button>
                </div>
              )}
            </div>
          </div>
        </div>
      </section>

      {/* 2. Horizontal Navigation Tabs Bar */}
      <section aria-label="Điều hướng tab nội dung" className="border-b border-border/60">
        <div className="flex items-center gap-8 overflow-x-auto scrollbar-none">
          <button
            type="button"
            onClick={() => setActiveTab('overview')}
            className={`pb-3.5 text-sm font-semibold border-b-2 transition-all flex items-center gap-2 shrink-0 ${
              activeTab === 'overview'
                ? 'border-[#f97316] text-[#f97316]'
                : 'border-transparent text-muted-foreground hover:text-foreground'
            }`}
          >
            <BookOpen className="h-4 w-4" />
            <span>Giới thiệu</span>
            <span className="sr-only">Tổng quan khóa học</span>
          </button>

          <button
            type="button"
            onClick={() => setActiveTab('chapters')}
            className={`pb-3.5 text-sm font-semibold border-b-2 transition-all flex items-center gap-2 shrink-0 ${
              activeTab === 'chapters'
                ? 'border-[#f97316] text-[#f97316]'
                : 'border-transparent text-muted-foreground hover:text-foreground'
            }`}
          >
            <Layers className="h-4 w-4" />
            <span>Danh sách chương</span>
            <span className="text-xs px-2 py-0.5 rounded-full bg-secondary/80 text-muted-foreground font-mono">
              {chapters.length}
            </span>
            <span className="sr-only">Mục lục chương bài học</span>
          </button>

          <button
            type="button"
            onClick={() => setActiveTab('comments')}
            className={`pb-3.5 text-sm font-semibold border-b-2 transition-all flex items-center gap-2 shrink-0 ${
              activeTab === 'comments'
                ? 'border-[#f97316] text-[#f97316]'
                : 'border-transparent text-muted-foreground hover:text-foreground'
            }`}
          >
            <MessageSquare className="h-4 w-4" />
            <span>Bình luận</span>
            <span className="text-xs px-2 py-0.5 rounded-full bg-secondary/80 text-muted-foreground font-mono">
              {totalCommentsCount}
            </span>
          </button>

          <button
            type="button"
            onClick={() => setActiveTab('reviews')}
            className={`pb-3.5 text-sm font-semibold border-b-2 transition-all flex items-center gap-2 shrink-0 ${
              activeTab === 'reviews'
                ? 'border-[#f97316] text-[#f97316]'
                : 'border-transparent text-muted-foreground hover:text-foreground'
            }`}
          >
            <Star className="h-4 w-4" />
            <span>Đánh giá</span>
            <span className="text-xs px-2 py-0.5 rounded-full bg-secondary/80 text-muted-foreground font-mono">
              {reviewCount}
            </span>
          </button>
        </div>
      </section>

      {/* 3. Tab 1 Content: Giới thiệu */}
      {activeTab === 'overview' && (
        <div className="space-y-12">
          {/* Section: Về khóa học này */}
          <section aria-labelledby="about-course-heading" className="space-y-6">
            <h2 id="about-course-heading" className="font-serif text-xl sm:text-2xl font-bold text-foreground">
              Về khóa học này
            </h2>

            <div className="space-y-4 text-sm sm:text-base leading-relaxed text-muted-foreground">
              {course.description ? (
                <p
                  className={`whitespace-pre-line ${
                    !isDescriptionExpanded && course.description.length > 400 ? 'line-clamp-5' : ''
                  }`}
                >
                  {course.description}
                </p>
              ) : (
                <p className="italic text-muted-foreground">
                  Chưa có mô tả chi tiết cho khóa học này.
                </p>
              )}
            </div>

            {course.description && course.description.length > 400 && (
              <div className="flex justify-center pt-2">
                <Button
                  type="button"
                  variant="outline"
                  size="pill"
                  onClick={() => setIsDescriptionExpanded(!isDescriptionExpanded)}
                  className="text-xs font-semibold text-muted-foreground hover:text-foreground"
                >
                  <span>{isDescriptionExpanded ? 'Thu gọn nội dung chi tiết' : 'Xem toàn bộ nội dung chi tiết'}</span>
                  {isDescriptionExpanded ? <ChevronUp className="h-3.5 w-3.5 ml-1.5" /> : <ChevronDown className="h-3.5 w-3.5 ml-1.5" />}
                </Button>
              </div>
            )}
          </section>

          {/* Section: Chương mới nhất */}
          <section aria-labelledby="latest-chapters-heading" className="space-y-4">
            <div className="flex items-center justify-between">
              <div className="flex items-center gap-2.5">
                <span className="w-1.5 h-5 rounded-full bg-[#f97316]" />
                <h2 id="latest-chapters-heading" className="font-serif text-lg sm:text-xl font-bold text-foreground">
                  Chương mới nhất
                </h2>
              </div>
              <button
                type="button"
                onClick={() => setActiveTab('chapters')}
                className="text-xs font-semibold text-[#f97316] hover:underline flex items-center gap-1"
              >
                <span>Xem tất cả {chapters.length} chương</span>
                <ChevronRight className="h-3.5 w-3.5" />
              </button>
            </div>

            <div className="space-y-3">
              {chapters.length === 0 ? (
                <div className="p-4 text-xs text-muted-foreground italic rounded-xl border border-dashed text-center">
                  Khóa học hiện chưa có chương bài học nào được đăng tải.
                </div>
              ) : (
                chapters.slice(-3).reverse().map((c, idx) => {
                  const num = c.position || idx + 1;
                  const formattedNum = num < 10 ? `0${num}` : num;
                  return (
                    <Link
                      key={c.id}
                      to={`/courses/${courseId}/learn/${c.id}`}
                      className="flex items-center justify-between p-4 rounded-xl border border-border/60 bg-card hover:bg-secondary/40 hover:border-primary/40 transition-all shadow-xs dark:bg-[#151622] group"
                    >
                      <div className="flex items-center gap-4">
                        <span className="px-2.5 py-1 rounded-lg bg-secondary text-xs font-bold text-muted-foreground font-mono shrink-0 group-hover:text-primary transition-colors">
                          Chương {formattedNum}
                        </span>
                        <div>
                          <h3 className="text-sm font-semibold text-foreground group-hover:text-primary transition-colors">
                            {c.title}
                          </h3>
                          {c.description && (
                            <p className="text-xs text-muted-foreground mt-0.5 line-clamp-1">
                              {c.description}
                            </p>
                          )}
                        </div>
                      </div>
                      <div className="flex items-center gap-3">
                        {c.accessMode === 'PROTECTED' && (
                          <span className="inline-flex items-center gap-1 text-[11px] font-medium text-amber-600 dark:text-amber-400 bg-amber-500/10 px-2 py-0.5 rounded-md">
                            <Lock className="h-3 w-3" />
                            Passcode
                          </span>
                        )}
                        <ChevronRight className="h-4 w-4 text-muted-foreground group-hover:text-primary group-hover:translate-x-0.5 transition-all" />
                      </div>
                    </Link>
                  );
                })
              )}
            </div>
          </section>

          {/* Section: Khóa học cùng tác giả */}
          <section aria-labelledby="author-courses-heading" className="space-y-4">
            <div className="flex items-center gap-2.5">
              <span className="w-1.5 h-5 rounded-full bg-[#f97316]" />
              <h2 id="author-courses-heading" className="font-serif text-lg sm:text-xl font-bold text-foreground">
                Khóa học cùng tác giả {authorName}
              </h2>
            </div>

            {authorCourses.length === 0 ? (
              <div className="p-4 text-xs text-muted-foreground italic rounded-xl border border-dashed text-center">
                Tác giả chưa có khóa học công khai nào khác.
              </div>
            ) : (
              <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4">
                {authorCourses.slice(0, 3).map((ac) => (
                  <Link
                    key={ac.id}
                    to={`/courses/${ac.id}`}
                    className="rounded-xl border border-border/60 bg-card overflow-hidden shadow-sm dark:bg-[#151622] hover:border-primary/40 transition-colors group"
                  >
                    <div className="aspect-video w-full bg-muted relative overflow-hidden">
                      <img
                        src={ac.coverUrl || defaultCourseCover}
                        alt={ac.name || ''}
                        onError={(e) => {
                          e.currentTarget.src = defaultCourseCover;
                        }}
                        className="h-full w-full object-cover group-hover:scale-105 transition-transform"
                      />
                      <span className="absolute top-2 left-2 px-2 py-0.5 rounded text-[10px] font-bold bg-orange-500 text-white">
                        {ac.status === 'COMPLETED' ? 'Đã hoàn thành' : 'Đang cập nhật'}
                      </span>
                    </div>
                    <div className="p-3.5 space-y-2">
                      <h3 className="text-xs font-semibold text-foreground line-clamp-2 leading-snug group-hover:text-brand-orange transition-colors">
                        {ac.name}
                      </h3>
                      <div className="flex items-center justify-between text-[11px] text-muted-foreground pt-1 border-t border-border/40">
                        <span className="flex items-center gap-1">
                          <Users className="h-3 w-3" /> {(ac.learnerCount ?? 0).toLocaleString('vi-VN')}
                        </span>
                        <span className="flex items-center gap-1 text-amber-500 font-semibold">
                          <Star className="h-3 w-3 fill-current" />{' '}
                          {ac.ratingAvg ? ac.ratingAvg.toFixed(1).replace('.', ',') : '0,0'}
                        </span>
                      </div>
                    </div>
                  </Link>
                ))}

                {course.owner?.id && (
                  <Link
                    to={`/users/${course.owner.id}`}
                    className="rounded-xl border border-dashed border-border/80 bg-card/60 flex flex-col items-center justify-center p-6 text-center hover:bg-card transition-colors group"
                  >
                    <div className="h-10 w-10 rounded-full border border-border bg-secondary flex items-center justify-center text-muted-foreground group-hover:text-primary transition-colors mb-3">
                      <ArrowRight className="h-4 w-4" />
                    </div>
                    <p className="text-xs font-bold text-foreground">Xem thêm</p>
                    <p className="text-[11px] text-muted-foreground mt-0.5">Hồ sơ tác giả {authorName}</p>
                  </Link>
                )}
              </div>
            )}
          </section>

          {/* Section: Đánh giá từ học viên (With rating input & submit form) */}
          <section aria-labelledby="student-reviews-heading" className="space-y-6">
            <div className="flex items-center gap-2.5">
              <span className="w-1.5 h-5 rounded-full bg-[#f97316]" />
              <h2 id="student-reviews-heading" className="font-serif text-lg sm:text-xl font-bold text-foreground">
                Đánh giá từ học viên
              </h2>
              <span className="text-xs px-2.5 py-0.5 rounded-full bg-secondary text-muted-foreground font-mono">
                {reviewCount} nhận xét
              </span>
            </div>

            {/* Rating Breakdown Card */}
            <div className="rounded-2xl border border-border/60 bg-card p-6 shadow-sm dark:bg-[#151622]">
              <div className="grid grid-cols-1 md:grid-cols-12 gap-8 items-center">
                {/* Left: Overall Score */}
                <div className="md:col-span-4 flex flex-col items-center justify-center text-center border-b md:border-b-0 md:border-r border-border/50 pb-6 md:pb-0">
                  <p className="text-5xl font-extrabold text-foreground tracking-tight">{ratingAvgText}</p>
                  <div className="flex items-center gap-1 text-amber-500 my-2">
                    {[1, 2, 3, 4, 5].map((s) => (
                      <Star
                        key={s}
                        className={`h-4 w-4 ${
                          avgRatingValue && s <= Math.round(avgRatingValue)
                            ? 'fill-current'
                            : 'text-muted-foreground/30'
                        }`}
                      />
                    ))}
                  </div>
                  <p className="text-xs text-muted-foreground">
                    {reviewCount > 0 ? `(Dựa trên ${reviewCount} đánh giá thực tế)` : '(Chưa có đánh giá nào)'}
                  </p>
                </div>

                {/* Right: Star Distribution Bars */}
                <div className="md:col-span-8 space-y-2 text-xs">
                  {[5, 4, 3, 2, 1].map((star) => {
                    const distCount =
                      Number(ratingDistribution[star] ?? ratingDistribution[String(star)] ?? 0);
                    const pct = reviewCount > 0 ? Math.round((distCount / reviewCount) * 100) : 0;
                    return (
                      <div key={star} className="flex items-center gap-3">
                        <span className="w-10 text-muted-foreground text-right shrink-0">{star} sao</span>
                        <div className="flex-1 h-2 rounded-full bg-secondary overflow-hidden">
                          <div className="h-full bg-[#f97316] rounded-full" style={{ width: `${pct}%` }} />
                        </div>
                        <span className="w-8 text-muted-foreground text-right font-mono">{pct}%</span>
                      </div>
                    );
                  })}
                </div>
              </div>
            </div>

            {/* FORM ĐÁNH GIÁ (Chọn sao, nội dung và nút gửi) */}
            <form
              onSubmit={handleSubmitReview}
              className="rounded-2xl border border-border/70 bg-card p-5 sm:p-6 shadow-sm dark:bg-[#151622] space-y-4"
            >
              <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3 border-b border-border/40 pb-3">
                <span className="text-sm font-bold text-foreground">Gửi đánh giá của bạn:</span>
                {/* Interactive Star Picker */}
                <StarRatingInput
                  value={reviewRating}
                  onChange={setReviewRating}
                  hoverValue={reviewHover}
                  onHoverChange={setReviewHover}
                />
              </div>

              {/* Review Textarea */}
              <textarea
                rows={3}
                value={reviewContent}
                onChange={(e) => setReviewContent(e.target.value)}
                placeholder="Chia sẻ cảm nhận, chất lượng giảng dạy và trải nghiệm học tập của bạn về khóa học này..."
                className="w-full rounded-xl border border-border/70 bg-background p-3.5 text-xs sm:text-sm text-foreground placeholder:text-muted-foreground focus:outline-none focus:ring-2 focus:ring-[#f97316]/50 resize-none transition-all"
              />

              {/* Submit Button */}
              <div className="flex justify-end">
                <Button
                  type="submit"
                  size="pill"
                  disabled={upsertReviewMutation.isPending}
                  className="bg-[#f97316] hover:bg-[#ea580c] text-white font-semibold px-6 text-xs sm:text-sm shadow-md"
                >
                  <Send className="h-3.5 w-3.5 mr-1.5" />
                  <span>{upsertReviewMutation.isPending ? 'Đang gửi...' : 'Gửi đánh giá'}</span>
                </Button>
              </div>
            </form>

            {/* Reviews List */}
            {reviewsList.length === 0 ? (
              <div className="p-6 text-xs text-muted-foreground italic rounded-xl border border-dashed text-center">
                Chưa có đánh giá nào cho khóa học này. Hãy là người đầu tiên chia sẻ cảm nhận!
              </div>
            ) : (
              <div className="space-y-4">
                {reviewsList.slice(0, 3).map((rev) => (
                  <div
                    key={rev.id}
                    className="rounded-xl border border-border/50 bg-card p-5 space-y-3 dark:bg-[#151622]"
                  >
                    <div className="flex items-start justify-between gap-4">
                      <div className="flex items-center gap-3">
                        {rev.user?.avatarUrl ? (
                          <img
                            src={rev.user.avatarUrl}
                            alt={rev.user.displayName}
                            className="h-9 w-9 rounded-full object-cover border border-border"
                          />
                        ) : (
                          <div className="h-9 w-9 rounded-full bg-primary/20 text-primary font-bold text-xs flex items-center justify-center">
                            {getInitials(rev.user?.displayName)}
                          </div>
                        )}
                        <div>
                          <p className="text-sm font-semibold text-foreground">
                            {rev.user?.displayName || 'Học viên'}
                          </p>
                          <p className="text-[11px] text-muted-foreground">
                            {formatDateVi(rev.createdAt)}
                          </p>
                        </div>
                      </div>
                      <RatingStarsDisplay rating={rev.rating} />
                    </div>
                    {rev.commentText && (
                      <p className="text-xs sm:text-sm text-foreground/90 leading-relaxed">
                        {rev.commentText}
                      </p>
                    )}

                    {/* Nested Author Reply */}
                    {rev.replyText && (
                      <div className="rounded-lg bg-secondary/50 p-3.5 border border-border/40 ml-4 sm:ml-8 mt-2 space-y-2">
                        <div className="flex items-center gap-2">
                          <CornerDownRight className="h-3.5 w-3.5 text-muted-foreground" />
                          <span className="text-xs font-bold text-foreground">{authorName}</span>
                          <span className="px-2 py-0.5 rounded-full bg-orange-500/15 text-orange-500 text-[10px] font-semibold">
                            Giảng viên
                          </span>
                          {rev.repliedAt && (
                            <span className="text-[10px] text-muted-foreground">
                              • {formatDateVi(rev.repliedAt)}
                            </span>
                          )}
                        </div>
                        <p className="text-xs text-muted-foreground leading-relaxed pl-5">
                          {rev.replyText}
                        </p>
                      </div>
                    )}
                  </div>
                ))}
              </div>
            )}

            {reviewCount > 3 && (
              <div className="flex justify-center pt-2">
                <Button
                  type="button"
                  variant="outline"
                  size="pill"
                  onClick={() => setActiveTab('reviews')}
                  className="text-xs font-semibold text-muted-foreground hover:text-foreground"
                >
                  <span>Xem tất cả {reviewCount} đánh giá</span>
                </Button>
              </div>
            )}
          </section>

          {/* Section: Khóa học tương tự có thể bạn quan tâm */}
          <section aria-labelledby="related-courses-heading" className="space-y-4">
            <div className="flex items-center gap-2.5">
              <span className="w-1.5 h-5 rounded-full bg-[#f97316]" />
              <h2 id="related-courses-heading" className="font-serif text-lg sm:text-xl font-bold text-foreground">
                Khóa học tương tự có thể bạn quan tâm
              </h2>
            </div>

            {relatedCourses.length === 0 ? (
              <div className="p-4 text-xs text-muted-foreground italic rounded-xl border border-dashed text-center">
                Chưa có khóa học tương tự nào.
              </div>
            ) : (
              <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4">
                {relatedCourses.slice(0, 4).map((rc) => (
                  <Link
                    key={rc.id}
                    to={`/courses/${rc.id}`}
                    className="rounded-xl border border-border/60 bg-card overflow-hidden shadow-sm dark:bg-[#151622] hover:border-primary/40 transition-colors group"
                  >
                    <div className="aspect-video w-full bg-muted relative overflow-hidden">
                      <img
                        src={rc.coverUrl || defaultCourseCover}
                        alt={rc.name || ''}
                        onError={(e) => {
                          e.currentTarget.src = defaultCourseCover;
                        }}
                        className="h-full w-full object-cover group-hover:scale-105 transition-transform"
                      />
                    </div>
                    <div className="p-3.5 space-y-2">
                      <h3 className="text-xs font-semibold text-foreground line-clamp-2 leading-snug group-hover:text-brand-orange transition-colors">
                        {rc.name}
                      </h3>
                      <p className="text-[11px] text-muted-foreground truncate">
                        {rc.owner?.displayName || 'Tác giả'}
                      </p>
                      <div className="flex items-center justify-between text-[11px] text-muted-foreground pt-1 border-t border-border/40">
                        <span className="flex items-center gap-1">
                          <Users className="h-3 w-3" /> {(rc.learnerCount ?? 0).toLocaleString('vi-VN')}
                        </span>
                        <span className="flex items-center gap-1 text-amber-500 font-semibold">
                          <Star className="h-3 w-3 fill-current" />{' '}
                          {rc.ratingAvg ? rc.ratingAvg.toFixed(1).replace('.', ',') : '0,0'}
                        </span>
                      </div>
                    </div>
                  </Link>
                ))}
              </div>
            )}
          </section>
        </div>
      )}

      {/* 4. Tab 2 Content: Danh sách chương (Syllabus) */}
      {activeTab === 'chapters' && (
        <section aria-labelledby="syllabus-heading" className="space-y-6">
          <div className="flex items-center justify-between border-b border-border/50 pb-4">
            <div>
              <h2 id="syllabus-heading" className="font-serif text-xl font-bold text-foreground">
                Mục lục chương bài học
              </h2>
              <p className="text-xs text-muted-foreground mt-1">
                {chapters.length > 0
                  ? `Tổng cộng ${chapters.length} chương bài học`
                  : 'Chưa có chương bài học nào'}
              </p>
            </div>
          </div>

          {isChaptersLoading ? (
            <div className="space-y-3">
              <Skeleton className="h-16 w-full rounded-xl" />
              <Skeleton className="h-16 w-full rounded-xl" />
              <Skeleton className="h-16 w-full rounded-xl" />
            </div>
          ) : chapters.length === 0 ? (
            <div className="text-center py-12 text-muted-foreground border border-dashed rounded-xl">
              Khóa học hiện chưa có chương bài học nào được đăng tải.
            </div>
          ) : (
            <div className="space-y-3">
              {chapters.map((c, idx) => {
                const num = c.position || idx + 1;
                const formattedNum = num < 10 ? `0${num}` : num;
                return (
                  <Link
                    key={c.id}
                    to={`/courses/${courseId}/learn/${c.id}`}
                    className="flex items-center justify-between p-4 rounded-xl border border-border/60 bg-card hover:bg-secondary/40 hover:border-primary/40 transition-all shadow-xs dark:bg-[#151622] group"
                  >
                    <div className="flex items-center gap-4">
                      <span className="px-2.5 py-1 rounded-lg bg-secondary text-xs font-bold text-muted-foreground font-mono shrink-0 group-hover:text-primary transition-colors">
                        Chương {formattedNum}
                      </span>
                      <div>
                        <h3 className="text-sm font-semibold text-foreground group-hover:text-primary transition-colors">
                          {c.title}
                        </h3>
                        {c.description && (
                          <p className="text-xs text-muted-foreground mt-0.5 line-clamp-1">
                            {c.description}
                          </p>
                        )}
                      </div>
                    </div>
                    <div className="flex items-center gap-3">
                      {c.accessMode === 'PROTECTED' && (
                        <span className="inline-flex items-center gap-1 text-[11px] font-medium text-amber-600 dark:text-amber-400 bg-amber-500/10 px-2 py-0.5 rounded-md">
                          <Lock className="h-3 w-3" />
                          Passcode
                        </span>
                      )}
                      <ChevronRight className="h-4 w-4 text-muted-foreground group-hover:text-primary group-hover:translate-x-0.5 transition-all" />
                    </div>
                  </Link>
                );
              })}
            </div>
          )}
        </section>
      )}

      {/* 5. Tab 3 Content: Bình luận */}
      {activeTab === 'comments' && courseId && (
        <section aria-label="Bình luận khóa học">
          <CommentSection courseId={courseId} isOwner={Boolean(isOwner)} />
        </section>
      )}

      {/* 6. Tab 4 Content: Đánh giá chi tiết (With interactive rating form) */}
      {activeTab === 'reviews' && (
        <section aria-labelledby="all-reviews-heading" className="space-y-6">
          <div className="flex items-center justify-between border-b border-border/50 pb-4">
            <div>
              <h2 id="all-reviews-heading" className="font-serif text-xl font-bold text-foreground">
                Tất cả {reviewCount} đánh giá
              </h2>
              <p className="text-xs text-muted-foreground mt-1">
                {reviewCount > 0
                  ? `Điểm trung bình ${ratingAvgText} / 5.0 từ người học thực tế`
                  : 'Chưa có đánh giá nào cho khóa học này'}
              </p>
            </div>
          </div>

          {/* Form đánh giá trong Tab Đánh giá */}
          <form
            onSubmit={handleSubmitReview}
            className="rounded-2xl border border-border/70 bg-card p-5 sm:p-6 shadow-sm dark:bg-[#151622] space-y-4"
          >
            <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3 border-b border-border/40 pb-3">
              <span className="text-sm font-bold text-foreground">Gửi đánh giá của bạn:</span>
              <StarRatingInput
                value={reviewRating}
                onChange={setReviewRating}
                hoverValue={reviewHover}
                onHoverChange={setReviewHover}
              />
            </div>

            <textarea
              rows={3}
              value={reviewContent}
              onChange={(e) => setReviewContent(e.target.value)}
              placeholder="Chia sẻ cảm nhận, chất lượng giảng dạy và trải nghiệm học tập của bạn về khóa học này..."
              className="w-full rounded-xl border border-border/70 bg-background p-3.5 text-xs sm:text-sm text-foreground placeholder:text-muted-foreground focus:outline-none focus:ring-2 focus:ring-[#f97316]/50 resize-none transition-all"
            />

            <div className="flex justify-end">
              <Button
                type="submit"
                size="pill"
                disabled={upsertReviewMutation.isPending}
                className="bg-[#f97316] hover:bg-[#ea580c] text-white font-semibold px-6 text-xs sm:text-sm shadow-md"
              >
                <Send className="h-3.5 w-3.5 mr-1.5" />
                <span>{upsertReviewMutation.isPending ? 'Đang gửi...' : 'Gửi đánh giá'}</span>
              </Button>
            </div>
          </form>

          {/* List of reviews */}
          {reviewsList.length === 0 ? (
            <div className="p-6 text-xs text-muted-foreground italic rounded-xl border border-dashed text-center">
              Chưa có đánh giá nào cho khóa học này.
            </div>
          ) : (
            <div className="space-y-4">
              {reviewsList.map((rev) => (
                <div
                  key={rev.id}
                  className="rounded-xl border border-border/50 bg-card p-5 space-y-3 dark:bg-[#151622]"
                >
                  <div className="flex items-start justify-between gap-4">
                    <div className="flex items-center gap-3">
                      {rev.user?.avatarUrl ? (
                        <img
                          src={rev.user.avatarUrl}
                          alt={rev.user.displayName}
                          className="h-9 w-9 rounded-full object-cover border border-border"
                        />
                      ) : (
                        <div className="h-9 w-9 rounded-full bg-primary/20 text-primary font-bold text-xs flex items-center justify-center">
                          {getInitials(rev.user?.displayName)}
                        </div>
                      )}
                      <div>
                        <p className="text-sm font-semibold text-foreground">
                          {rev.user?.displayName || 'Học viên'}
                        </p>
                        <p className="text-[11px] text-muted-foreground">
                          {formatDateVi(rev.createdAt)}
                        </p>
                      </div>
                    </div>
                    <RatingStarsDisplay rating={rev.rating} />
                  </div>
                  {rev.commentText && (
                    <p className="text-xs sm:text-sm text-foreground/90 leading-relaxed">
                      {rev.commentText}
                    </p>
                  )}
                  {rev.replyText && (
                    <div className="rounded-lg bg-secondary/50 p-3.5 border border-border/40 ml-4 sm:ml-8 mt-2 space-y-2">
                      <div className="flex items-center gap-2">
                        <CornerDownRight className="h-3.5 w-3.5 text-muted-foreground" />
                        <span className="text-xs font-bold text-foreground">{authorName}</span>
                        <span className="px-2 py-0.5 rounded-full bg-orange-500/15 text-orange-500 text-[10px] font-semibold">
                          Giảng viên
                        </span>
                      </div>
                      <p className="text-xs text-muted-foreground leading-relaxed pl-5">
                        {rev.replyText}
                      </p>
                    </div>
                  )}
                </div>
              ))}
            </div>
          )}
        </section>
      )}

      {/* Confirmation Dialog for Leaving Course */}
      <Dialog open={isLeaveDialogOpen} onOpenChange={setIsLeaveDialogOpen}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>Xác nhận rời khỏi khóa học?</DialogTitle>
            <DialogDescription>
              Bạn có chắc chắn muốn rời khỏi khóa học &ldquo;{courseTitle}&rdquo;? Tiến độ học tập cá nhân của bạn sẽ được bảo lưu, nhưng bạn sẽ không thể tiếp tục truy cập các nội dung giới hạn nếu đây là khóa học riêng tư.
            </DialogDescription>
          </DialogHeader>
          <DialogFooter>
            <Button
              type="button"
              variant="outline"
              onClick={() => setIsLeaveDialogOpen(false)}
              disabled={leaveMutation.isPending}
            >
              Hủy bỏ
            </Button>
            <Button
              type="button"
              variant="destructive"
              onClick={handleLeaveCourse}
              disabled={leaveMutation.isPending}
            >
              {leaveMutation.isPending ? 'Đang rời...' : 'Xác nhận rời khóa'}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

      {/* Course Report Modal */}
      {courseId ? (
        <ReportModal
          isOpen={isReportModalOpen}
          onClose={() => setIsReportModalOpen(false)}
          targetType="COURSE"
          targetId={courseId}
          targetTitle={courseTitle}
          targetThumbnailUrl={course?.coverUrl || undefined}
        />
      ) : null}
    </div>
  );
}
