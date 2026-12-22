import { Link, useParams } from 'react-router-dom';
import {
  CheckCircle2,
  FileText,
  Award,
  ArrowLeft,
} from 'lucide-react';
import { ErrorState, Skeleton } from '@/shared/ui';
import { useCourseQuery } from '@/features/course/api/courseApi';
import { useMyGradebook } from '../api/assessmentApi';

interface CloAchievementItem {
  cloId?: string;
  code?: string;
  description?: string;
  bloomLevelCode?: string;
  achieved?: boolean;
  percent?: number;
  score?: number;
}

export function LearnerGradebookPage() {
  const { courseId = '' } = useParams<{ courseId: string }>();

  const { data: course } = useCourseQuery(courseId);
  const {
    data: gradebook,
    isLoading,
    isError,
    error,
    refetch,
  } = useMyGradebook(courseId);

  if (isLoading) {
    return (
      <div className="mx-auto max-w-[1280px] px-4 sm:px-6 py-8 space-y-6">
        <Skeleton className="h-32 w-full rounded-2xl" />
        <Skeleton className="h-64 w-full rounded-2xl" />
      </div>
    );
  }

  if (isError) {
    return (
      <div className="mx-auto max-w-[1280px] px-4 sm:px-6 py-12">
        <ErrorState
          title="Không thể tải bảng điểm khóa học"
          error={error}
          onRetry={() => refetch()}
        />
      </div>
    );
  }

  const components = gradebook?.components ?? [];
  const cloAchievements = (gradebook?.cloAchievements ?? []) as CloAchievementItem[];
  const gradedCount = components.filter((c) => c.status === 'GRADED').length;
  const achievedCloCount = cloAchievements.filter((c) => c.achieved).length;

  const hasTotalGrade =
    gradebook?.totalGrade !== null && gradebook?.totalGrade !== undefined;
  const displayScore = hasTotalGrade ? gradebook!.totalGrade!.toFixed(2) : 'Chưa có';
  const courseTitle = course?.name || 'Khóa học';

  const statusLabel = (status: string) => {
    switch (status) {
      case 'GRADED':
        return 'Đã chấm';
      case 'PENDING_MANUAL':
        return 'Chờ chấm';
      case 'NOT_DUE':
        return 'Chưa đến hạn';
      default:
        return 'Chưa làm';
    }
  };

  return (
    <div className="mx-auto max-w-[1280px] px-4 sm:px-6 py-6 sm:py-8 space-y-8 text-foreground">
      {/* Header Row */}
      <div className="space-y-3">
        <Link
          to={`/courses/${courseId}`}
          className="inline-flex items-center gap-1.5 text-xs font-semibold text-muted-foreground hover:text-foreground transition-colors"
        >
          <ArrowLeft className="w-3.5 h-3.5" />
          <span>Quay lại khóa học</span>
        </Link>

        <div className="flex items-center gap-2.5">
          <span className="w-1 h-6 rounded-full bg-[#f97316] shrink-0" />
          <div>
            <h1 className="text-2xl sm:text-3xl font-serif font-bold tracking-tight">
              Bảng điểm: {courseTitle}
            </h1>
            <p className="text-xs text-muted-foreground mt-0.5">
              Kết quả học tập &amp; Sổ điểm của bạn
            </p>
          </div>
        </div>
      </div>

      {/* TOP SUMMARY CARD */}
      <div className="rounded-2xl border border-border bg-card p-5 sm:p-6 shadow-xs flex flex-col md:flex-row md:items-center justify-between gap-6">
        <div className="space-y-2">
          <span className="text-[11px] font-bold tracking-wider text-muted-foreground uppercase">
            ĐIỂM TỔNG KẾT TÍCH LŨY
          </span>
          <div className="flex items-baseline gap-1">
            <span className="text-3xl sm:text-4xl font-extrabold">{displayScore}</span>
            {hasTotalGrade && (
              <span className="text-sm text-muted-foreground font-normal">/ 10</span>
            )}
          </div>
          <div className="flex items-center gap-2 pt-1 flex-wrap">
            {gradebook?.classification && (
              <span className="px-2.5 py-0.5 rounded-full text-xs font-semibold bg-amber-500/15 text-amber-500 border border-amber-500/30 inline-flex items-center gap-1.5">
                <span className="w-1.5 h-1.5 rounded-full bg-amber-500" />
                <span>{gradebook.classification}</span>
              </span>
            )}

            <span
              className={`px-2.5 py-0.5 rounded-full text-xs font-semibold inline-flex items-center gap-1.5 border ${
                gradebook?.allCloAchieved
                  ? 'bg-emerald-500/15 text-emerald-500 border-emerald-500/30'
                  : 'bg-muted text-muted-foreground border-border'
              }`}
            >
              <Award className="w-3.5 h-3.5" />
              <span>{gradebook?.allCloAchieved ? 'ĐẠT KHÓA HỌC' : 'ĐANG THEO HỌC'}</span>
            </span>
          </div>
        </div>

        {/* Stat Blocks */}
        <div className="flex items-center gap-3 sm:gap-4 justify-between sm:justify-end">
          <div className="min-w-[110px] px-4 py-2.5 rounded-xl bg-muted/40 border border-border/60">
            <div className="flex items-center gap-1.5 text-sky-500 mb-0.5">
              <CheckCircle2 className="w-4 h-4" />
              <span className="text-base sm:text-lg font-bold text-foreground">
                {gradedCount} / {components.length}
              </span>
            </div>
            <span className="text-[11px] text-muted-foreground font-medium">
              Thành phần đã chấm
            </span>
          </div>

          <div className="min-w-[110px] px-4 py-2.5 rounded-xl bg-muted/40 border border-border/60">
            <div className="flex items-center gap-1.5 text-emerald-500 mb-0.5">
              <Award className="w-4 h-4" />
              <span className="text-base sm:text-lg font-bold text-foreground">
                {achievedCloCount} / {cloAchievements.length}
              </span>
            </div>
            <span className="text-[11px] text-muted-foreground font-medium">
              CLO đã đạt
            </span>
          </div>
        </div>
      </div>

      {/* SECTION 2: BẢNG ĐIỂM THÀNH PHẦN */}
      <section className="space-y-3">
        <div className="flex items-center gap-2.5">
          <span className="w-1 h-5 rounded-full bg-[#f97316]" />
          <h2 className="text-sm font-bold tracking-wider uppercase">
            BẢNG ĐIỂM THÀNH PHẦN
          </h2>
        </div>

        <div className="rounded-2xl border border-border bg-card p-5 sm:p-6 overflow-x-auto shadow-xs">
          {components.length === 0 ? (
            <p className="py-8 text-center text-xs text-muted-foreground">
              Khóa học này chưa có thành phần đánh giá nào.
            </p>
          ) : (
            <table className="w-full text-left border-collapse min-w-[600px]">
              <thead>
                <tr className="border-b border-border text-[11px] font-semibold text-muted-foreground uppercase tracking-wider">
                  <th className="py-2.5 pr-4">THÀNH PHẦN ĐÁNH GIÁ</th>
                  <th className="py-2.5 px-4 text-center">TRỌNG SỐ</th>
                  <th className="py-2.5 px-4 text-center">TRẠNG THÁI</th>
                  <th className="py-2.5 pl-4 text-right">ĐIỂM SỐ / TỐI ĐA</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border/60 text-xs">
                {components.map((item) => {
                  const scoreVal = item.final ?? item.latest ?? item.highest ?? item.average;
                  return (
                    <tr key={item.blockId} className="hover:bg-muted/30 transition-colors">
                      <td className="py-3.5 pr-4">
                        <div className="flex items-center gap-2.5 font-semibold">
                          <FileText className="w-4 h-4 text-brand-orange shrink-0" />
                          <div>
                            <p>{item.title}</p>
                            {item.feedback && (
                              <p className="text-[11px] font-normal text-muted-foreground mt-0.5">
                                Nhận xét: {item.feedback}
                              </p>
                            )}
                          </div>
                        </div>
                      </td>

                      <td className="py-3.5 px-4 text-center text-muted-foreground font-medium">
                        {item.courseWeight}%
                      </td>

                      <td className="py-3.5 px-4 text-center text-muted-foreground">
                        {statusLabel(item.status)}
                      </td>

                      <td className="py-3.5 pl-4 text-right font-bold">
                        {scoreVal !== null && scoreVal !== undefined
                          ? `${scoreVal} / ${item.maxScore}`
                          : `- / ${item.maxScore}`}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          )}
        </div>
      </section>

      {/* SECTION 3: MỨC ĐẠT CHUẨN ĐẦU RA MÔN HỌC (CLO) */}
      <section className="space-y-3">
        <div className="flex items-center gap-2.5">
          <span className="w-1 h-5 rounded-full bg-[#f97316]" />
          <h2 className="text-sm font-bold tracking-wider uppercase">
            MỨC ĐẠT CHUẨN ĐẦU RA MÔN HỌC (CLO)
          </h2>
        </div>

        {cloAchievements.length === 0 ? (
          <div className="rounded-2xl border border-dashed border-border bg-card/50 p-6 text-center text-xs text-muted-foreground">
            Chưa có dữ liệu mức đạt chuẩn đầu ra (CLO).
          </div>
        ) : (
          <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
            {cloAchievements.map((clo, idx) => {
              const pct = Math.round(clo.percent ?? clo.score ?? 0);
              return (
                <div
                  key={clo.cloId || clo.code || idx}
                  className="rounded-2xl border border-border bg-card p-4 sm:p-5 shadow-xs space-y-2"
                >
                  <div className="flex items-center justify-between gap-4">
                    <div className="min-w-0">
                      <span className="text-sm font-extrabold text-amber-500">
                        {clo.code || `CLO ${idx + 1}`}
                      </span>
                      {clo.description && (
                        <p className="text-xs text-foreground mt-0.5">{clo.description}</p>
                      )}
                    </div>
                    <div className="text-right shrink-0">
                      <span className="text-sm font-extrabold">{pct}%</span>
                      <span
                        className={`block px-2 py-0.5 rounded text-[10px] font-semibold mt-0.5 ${
                          clo.achieved
                            ? 'bg-emerald-500/15 text-emerald-500 border border-emerald-500/30'
                            : 'bg-muted text-muted-foreground border border-border'
                        }`}
                      >
                        {clo.achieved ? 'Đạt' : 'Chưa đạt'}
                      </span>
                    </div>
                  </div>
                  <div className="h-1.5 w-full rounded-full bg-muted overflow-hidden">
                    <div
                      className="h-full rounded-full bg-[#f97316] transition-all duration-500"
                      style={{ width: `${Math.min(100, Math.max(0, pct))}%` }}
                    />
                  </div>
                </div>
              );
            })}
          </div>
        )}
      </section>
    </div>
  );
}
