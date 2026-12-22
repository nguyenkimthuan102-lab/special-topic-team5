import { ChevronRight } from 'lucide-react';
import { Link } from 'react-router-dom';
import defaultCourseCover from '@/assets/courses';
import { useSearchCoursesQuery } from '@/features/discovery/api/discoveryApi';

export function NewLaunchAndCompletedSection() {
  const { data: newLaunchData, isLoading: isLoadingNew } = useSearchCoursesQuery({
    sort: 'NEWEST_LAUNCH',
    page: 1,
    pageSize: 5,
  });

  const { data: completedData, isLoading: isLoadingCompleted } = useSearchCoursesQuery({
    status: 'COMPLETED',
    sort: 'RECENTLY_UPDATED',
    page: 1,
    pageSize: 5,
  });

  const newLaunchCourses = newLaunchData?.items ?? [];
  const completedCourses = completedData?.items ?? [];

  return (
    <section className="grid grid-cols-1 md:grid-cols-2 gap-6">
      {/* Column Left: MỚI RA MẮT */}
      <div className="rounded-2xl border border-border bg-card p-4 sm:p-5 shadow-xs space-y-3">
        <div className="flex items-center justify-between border-b border-border/60 pb-3">
          <div className="flex items-center gap-2.5">
            <span className="h-5 w-1 rounded-full bg-brand-orange" aria-hidden="true" />
            <h3 className="font-serif text-base sm:text-lg font-bold text-foreground">
              MỚI RA MẮT
            </h3>
          </div>
          <Link
            to="/courses?sort=NEWEST_LAUNCH"
            className="flex items-center gap-0.5 text-xs sm:text-sm font-semibold text-brand-orange hover:underline"
          >
            <span>Xem tất cả</span>
            <ChevronRight className="h-4 w-4" />
          </Link>
        </div>

        <div className="space-y-1.5">
          {isLoadingNew ? (
            Array.from({ length: 3 }).map((_, idx) => (
              <div key={idx} className="h-12 rounded-xl bg-muted/40 animate-pulse" />
            ))
          ) : newLaunchCourses.length === 0 ? (
            <p className="py-6 text-center text-xs text-muted-foreground">
              Chưa có khóa học mới ra mắt.
            </p>
          ) : (
            newLaunchCourses.slice(0, 5).map((c) => (
              <div
                key={c.id}
                className="flex items-center justify-between gap-3 p-2 rounded-xl hover:bg-muted/40 transition-colors group"
              >
                <div className="flex items-center gap-3 min-w-0">
                  <div className="h-9 w-9 shrink-0 rounded-xl overflow-hidden border border-border/60 bg-muted">
                    <img
                      src={c.coverUrl || defaultCourseCover}
                      alt={c.name || ''}
                      onError={(e) => {
                        e.currentTarget.src = defaultCourseCover;
                      }}
                      className="h-full w-full object-cover"
                    />
                  </div>
                  <div className="min-w-0 truncate">
                    <Link
                      to={`/courses/${c.id}`}
                      className="line-clamp-1 font-bold text-xs sm:text-sm text-foreground group-hover:text-brand-orange transition-colors"
                    >
                      {c.name}
                    </Link>
                    <p className="text-[11px] text-muted-foreground truncate">
                      {c.owner?.displayName || 'Tác giả'}
                    </p>
                  </div>
                </div>

                <div className="text-right text-[11px] text-muted-foreground shrink-0">
                  <div className="font-medium text-foreground/80">
                    {c.ratingAvg ? `⭐ ${c.ratingAvg.toFixed(1)}` : c.tags?.[0] || 'Mới'}
                  </div>
                  <div>{(c.learnerCount ?? 0).toLocaleString('vi-VN')} học viên</div>
                </div>
              </div>
            ))
          )}
        </div>
      </div>

      {/* Column Right: ĐÃ HOÀN THÀNH */}
      <div className="rounded-2xl border border-border bg-card p-4 sm:p-5 shadow-xs space-y-3">
        <div className="flex items-center justify-between border-b border-border/60 pb-3">
          <div className="flex items-center gap-2.5">
            <span className="h-5 w-1 rounded-full bg-brand-orange" aria-hidden="true" />
            <h3 className="font-serif text-base sm:text-lg font-bold text-foreground">
              ĐÃ HOÀN THÀNH
            </h3>
          </div>
          <Link
            to="/courses?status=COMPLETED"
            className="flex items-center gap-0.5 text-xs sm:text-sm font-semibold text-brand-orange hover:underline"
          >
            <span>Xem tất cả</span>
            <ChevronRight className="h-4 w-4" />
          </Link>
        </div>

        <div className="space-y-1.5">
          {isLoadingCompleted ? (
            Array.from({ length: 3 }).map((_, idx) => (
              <div key={idx} className="h-12 rounded-xl bg-muted/40 animate-pulse" />
            ))
          ) : completedCourses.length === 0 ? (
            <p className="py-6 text-center text-xs text-muted-foreground">
              Chưa có khóa học đã hoàn thành.
            </p>
          ) : (
            completedCourses.slice(0, 5).map((c) => (
              <div
                key={c.id}
                className="flex items-center justify-between gap-3 p-2 rounded-xl hover:bg-muted/40 transition-colors group"
              >
                <div className="flex items-center gap-3 min-w-0">
                  <div className="h-9 w-9 shrink-0 rounded-xl overflow-hidden border border-border/60 bg-muted">
                    <img
                      src={c.coverUrl || defaultCourseCover}
                      alt={c.name || ''}
                      onError={(e) => {
                        e.currentTarget.src = defaultCourseCover;
                      }}
                      className="h-full w-full object-cover"
                    />
                  </div>
                  <div className="min-w-0 truncate">
                    <span className="inline-block rounded-md bg-emerald-500/15 border border-emerald-500/30 px-1.5 py-0.2 text-[9px] font-semibold text-emerald-400 mb-0.5">
                      Đã hoàn thành
                    </span>
                    <Link
                      to={`/courses/${c.id}`}
                      className="line-clamp-1 font-bold text-xs sm:text-sm text-foreground group-hover:text-emerald-400 transition-colors"
                    >
                      {c.name}
                    </Link>
                    <p className="text-[11px] text-muted-foreground truncate">
                      {c.owner?.displayName || 'Tác giả'}
                    </p>
                  </div>
                </div>

                <div className="text-right text-[11px] text-muted-foreground shrink-0">
                  <div className="font-medium text-foreground/80">
                    {(c.nominationCount ?? 0).toLocaleString('vi-VN')} đề cử
                  </div>
                  <div>{(c.learnerCount ?? 0).toLocaleString('vi-VN')} học viên</div>
                </div>
              </div>
            ))
          )}
        </div>
      </div>
    </section>
  );
}
