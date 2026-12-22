import { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { useQueries } from '@tanstack/react-query';
import {
  FolderOpen,
  CheckCircle2,
  BookOpen,
  Award,
  ArrowRight,
  Bookmark,
  Clock,
  GraduationCap,
} from 'lucide-react';
import { apiClient, queryKeys, unwrapApi } from '@/shared/api';
import { Skeleton, ErrorState } from '@/shared/ui';
import { useMyCoursesQuery } from '@/features/course/api/courseApi';
import { useMyBookmarksQuery, type ProgressDto } from '../api/learningApi';
import defaultCourseCover from '@/assets/courses';

function formatRelativeDate(isoDate?: string | null): string {
  if (!isoDate) return 'Chưa có hoạt động';
  const d = new Date(isoDate);
  if (Number.isNaN(d.getTime())) return 'Chưa có hoạt động';
  return d.toLocaleDateString('vi-VN', {
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
  });
}

export function LearningDashboardPage() {
  const [selectedCourseFilter, setSelectedCourseFilter] = useState<string>('ALL');

  const {
    data: enrolledData,
    isLoading: isCoursesLoading,
    isError: isCoursesError,
    error: coursesError,
    refetch: refetchCourses,
  } = useMyCoursesQuery({ relation: 'ENROLLED_ACTIVE', page: 1, pageSize: 50 });

  const { data: bookmarks = [] } = useMyBookmarksQuery();

  const enrolledCourses = enrolledData?.items ?? [];

  const progressQueries = useQueries({
    queries: enrolledCourses
      .filter((c) => Boolean(c.id))
      .map((c) => {
        const courseId = c.id!;
        return {
          queryKey: queryKeys.learning.progress(courseId),
          queryFn: async (): Promise<ProgressDto> => {
            const res = await unwrapApi(
              apiClient.GET('/courses/{courseId}/progress', {
                params: { path: { courseId } },
              })
            );
            return res as unknown as ProgressDto;
          },
          staleTime: 30_000,
        };
      }),
  });

  const enrichedCourses = useMemo(() => {
    return enrolledCourses.map((course, idx) => {
      const progress = progressQueries[idx]?.data;
      const chaptersList = progress?.chapters ?? [];
      const totalChapters = chaptersList.length;
      const completedChapters = progress?.completedChapterIds?.length ?? 0;
      const percent = Math.round(progress?.percent ?? course.progressPercent ?? 0);
      const isCompleted = Boolean(progress?.courseCompletedAt) || percent >= 100;

      return {
        id: course.id || '',
        name: course.name || 'Khóa học',
        coverUrl: course.coverUrl || defaultCourseCover,
        authorName: course.owner?.displayName || 'Tác giả',
        totalChapters,
        completedChapters,
        percent,
        isCompleted,
        completionDate: progress?.courseCompletedAt,
        lastActivityAt: progress?.lastActivityAt,
      };
    });
  }, [enrolledCourses, progressQueries]);

  const completedCount = enrichedCourses.filter((c) => c.isCompleted).length;
  const inProgressCount = enrichedCourses.filter((c) => !c.isCompleted).length;
  const avgPercent =
    enrichedCourses.length > 0
      ? Math.round(
          enrichedCourses.reduce((acc, c) => acc + c.percent, 0) / enrichedCourses.length
        )
      : 0;

  const filteredCourses =
    selectedCourseFilter === 'ALL'
      ? enrichedCourses
      : selectedCourseFilter === 'COMPLETED'
        ? enrichedCourses.filter((c) => c.isCompleted)
        : selectedCourseFilter === 'IN_PROGRESS'
          ? enrichedCourses.filter((c) => !c.isCompleted)
          : enrichedCourses.filter((c) => c.id === selectedCourseFilter);

  const radius = 54;
  const circumference = 2 * Math.PI * radius;
  const strokeDashoffset = circumference * (1 - avgPercent / 100);

  if (isCoursesLoading) {
    return (
      <div className="mx-auto max-w-[1280px] space-y-6 px-4 py-8 sm:px-6">
        <Skeleton className="h-24 w-full rounded-2xl" />
        <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4">
          {[1, 2, 3, 4].map((i) => (
            <Skeleton key={i} className="h-28 w-full rounded-2xl" />
          ))}
        </div>
        <Skeleton className="h-64 w-full rounded-2xl" />
      </div>
    );
  }

  if (isCoursesError) {
    return (
      <div className="mx-auto max-w-[1280px] px-4 py-12 sm:px-6">
        <ErrorState
          title="Không thể tải tiến độ học tập"
          error={coursesError}
          onRetry={() => refetchCourses()}
        />
      </div>
    );
  }

  return (
    <div className="mx-auto max-w-[1280px] space-y-8 px-4 py-8 sm:px-6 text-foreground">
      {/* Header + Filter */}
      <div className="flex flex-col md:flex-row md:items-center justify-between gap-4 rounded-2xl border border-border bg-card px-6 py-5 shadow-xs">
        <div>
          <h1 className="font-serif text-2xl sm:text-3xl font-bold tracking-tight">
            Tiến độ học tập
          </h1>
          <p className="text-xs sm:text-sm text-muted-foreground mt-1">
            Tổng quan quá trình học tập thực tế từ các khóa học bạn đã ghi danh
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <select
            value={selectedCourseFilter}
            onChange={(e) => setSelectedCourseFilter(e.target.value)}
            aria-label="Lọc khóa học"
            className="rounded-xl border border-border bg-background px-3 py-2 text-xs font-medium text-foreground focus:outline-none focus:ring-2 focus:ring-brand-orange/40"
          >
            <option value="ALL">Tất cả khóa học ({enrichedCourses.length})</option>
            <option value="IN_PROGRESS">Đang học ({inProgressCount})</option>
            <option value="COMPLETED">Đã hoàn thành ({completedCount})</option>
          </select>
        </div>
      </div>

      {/* KPI Cards */}
      <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4">
        <div className="rounded-2xl border border-border bg-card p-5 shadow-xs flex items-center gap-4">
          <div className="p-3 rounded-xl bg-brand-orange/15 text-brand-orange">
            <FolderOpen className="h-6 w-6" />
          </div>
          <div>
            <p className="text-xs text-muted-foreground font-medium">Đã ghi danh</p>
            <p className="text-2xl font-bold">{enrichedCourses.length} khóa</p>
          </div>
        </div>

        <div className="rounded-2xl border border-border bg-card p-5 shadow-xs flex items-center gap-4">
          <div className="p-3 rounded-xl bg-blue-500/15 text-blue-500">
            <BookOpen className="h-6 w-6" />
          </div>
          <div>
            <p className="text-xs text-muted-foreground font-medium">Đang học</p>
            <p className="text-2xl font-bold">{inProgressCount} khóa</p>
          </div>
        </div>

        <div className="rounded-2xl border border-border bg-card p-5 shadow-xs flex items-center gap-4">
          <div className="p-3 rounded-xl bg-emerald-500/15 text-emerald-500">
            <CheckCircle2 className="h-6 w-6" />
          </div>
          <div>
            <p className="text-xs text-muted-foreground font-medium">Đã hoàn thành</p>
            <p className="text-2xl font-bold">{completedCount} khóa</p>
          </div>
        </div>

        <div className="rounded-2xl border border-border bg-card p-5 shadow-xs flex items-center gap-4">
          <div className="p-3 rounded-xl bg-amber-500/15 text-amber-500">
            <Bookmark className="h-6 w-6" />
          </div>
          <div>
            <p className="text-xs text-muted-foreground font-medium">Bookmark đã lưu</p>
            <p className="text-2xl font-bold">{bookmarks.length} dấu trang</p>
          </div>
        </div>
      </div>

      {/* Main Content: Average Progress Ring + Course Progress List */}
      <div className="grid grid-cols-1 lg:grid-cols-12 gap-6">
        {/* Progress Ring Card */}
        <div className="lg:col-span-4 rounded-2xl border border-border bg-card p-6 shadow-xs flex flex-col items-center justify-center text-center space-y-4">
          <h2 className="font-serif text-lg font-bold">Mức độ hoàn thành trung bình</h2>
          <div className="relative h-36 w-36 flex items-center justify-center">
            <svg className="h-full w-full -rotate-90" viewBox="0 0 128 128">
              <circle
                cx="64"
                cy="64"
                r={radius}
                fill="none"
                stroke="currentColor"
                strokeWidth="10"
                className="text-secondary"
              />
              <circle
                cx="64"
                cy="64"
                r={radius}
                fill="none"
                stroke="#f97316"
                strokeWidth="10"
                strokeLinecap="round"
                strokeDasharray={circumference}
                strokeDashoffset={strokeDashoffset}
                className="transition-all duration-700"
              />
            </svg>
            <div className="absolute inset-0 flex flex-col items-center justify-center">
              <span className="text-3xl font-extrabold">{avgPercent}%</span>
              <span className="text-[11px] text-muted-foreground">Trung bình</span>
            </div>
          </div>
          <p className="text-xs text-muted-foreground">
            Tính trên {enrichedCourses.length} khóa học bạn đang tham gia.
          </p>
          <Link
            to="/me/bookmarks"
            className="inline-flex items-center gap-1.5 text-xs font-semibold text-brand-orange hover:underline"
          >
            <Bookmark className="h-3.5 w-3.5" />
            <span>Xem danh sách bookmark ({bookmarks.length})</span>
          </Link>
        </div>

        {/* Courses Progress List */}
        <div className="lg:col-span-8 space-y-4">
          <div className="flex items-center justify-between">
            <h2 className="font-serif text-lg font-bold">Danh sách khóa học của bạn</h2>
            <Link
              to="/courses"
              className="text-xs font-semibold text-brand-orange hover:underline flex items-center gap-1"
            >
              <span>Tìm thêm khóa học</span>
              <ArrowRight className="h-3.5 w-3.5" />
            </Link>
          </div>

          {filteredCourses.length === 0 ? (
            <div className="rounded-2xl border border-dashed border-border bg-card/50 p-10 text-center space-y-3">
              <GraduationCap className="h-8 w-8 mx-auto text-muted-foreground" />
              <p className="text-sm font-medium text-foreground">
                Bạn chưa ghi danh khóa học nào phù hợp bộ lọc này.
              </p>
              <Link
                to="/courses"
                className="inline-flex items-center gap-2 rounded-full bg-brand-orange px-5 py-2 text-xs font-semibold text-white hover:bg-[#ea6d10] transition-colors"
              >
                Khám phá khóa học
              </Link>
            </div>
          ) : (
            <div className="space-y-3">
              {filteredCourses.map((course) => (
                <div
                  key={course.id}
                  className="flex flex-col sm:flex-row sm:items-center justify-between gap-4 rounded-2xl border border-border bg-card p-4 shadow-xs hover:border-brand-orange/40 transition-all"
                >
                  <div className="flex items-start gap-4 min-w-0 flex-1">
                    <div className="h-16 w-24 shrink-0 overflow-hidden rounded-xl border border-border bg-muted">
                      <img
                        src={course.coverUrl}
                        alt={course.name}
                        onError={(e) => {
                          e.currentTarget.src = defaultCourseCover;
                        }}
                        className="h-full w-full object-cover"
                      />
                    </div>

                    <div className="min-w-0 flex-1 space-y-1.5">
                      <div className="flex items-center gap-2 flex-wrap">
                        <Link
                          to={`/courses/${course.id}`}
                          className="font-serif text-sm sm:text-base font-bold text-foreground hover:text-brand-orange transition-colors truncate"
                        >
                          {course.name}
                        </Link>
                        {course.isCompleted && (
                          <span className="inline-flex items-center gap-1 rounded-full bg-emerald-500/15 px-2 py-0.5 text-[10px] font-semibold text-emerald-500">
                            <Award className="h-3 w-3" /> Hoàn thành
                          </span>
                        )}
                      </div>

                      <p className="text-xs text-muted-foreground">
                        Giảng viên: {course.authorName}
                        {course.totalChapters > 0 && (
                          <>
                            {' • '}
                            {course.completedChapters}/{course.totalChapters} chương
                          </>
                        )}
                      </p>

                      <div className="flex items-center gap-3 pt-1">
                        <div className="h-1.5 flex-1 overflow-hidden rounded-full bg-secondary">
                          <div
                            className={`h-full rounded-full transition-all duration-500 ${
                              course.isCompleted ? 'bg-emerald-500' : 'bg-brand-orange'
                            }`}
                            style={{ width: `${course.percent}%` }}
                          />
                        </div>
                        <span className="text-xs font-bold shrink-0">{course.percent}%</span>
                      </div>

                      <div className="flex items-center gap-1.5 text-[11px] text-muted-foreground">
                        <Clock className="h-3 w-3" />
                        <span>Hoạt động gần nhất: {formatRelativeDate(course.lastActivityAt)}</span>
                      </div>
                    </div>
                  </div>

                  <div className="flex sm:flex-col items-center sm:items-end gap-2 shrink-0">
                    <Link
                      to={`/courses/${course.id}/learn`}
                      className="inline-flex items-center gap-1.5 rounded-full bg-brand-orange px-4 py-1.5 text-xs font-semibold text-white hover:bg-[#ea6d10] transition-colors"
                    >
                      <span>{course.isCompleted ? 'Ôn tập' : 'Tiếp tục học'}</span>
                      <ArrowRight className="h-3.5 w-3.5" />
                    </Link>
                    <Link
                      to={`/courses/${course.id}/grades`}
                      className="text-[11px] font-semibold text-muted-foreground hover:text-foreground transition-colors"
                    >
                      Xem bảng điểm
                    </Link>
                  </div>
                </div>
              ))}
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
