import { useState } from 'react';
import { Heart, Star, Flame, Crown } from 'lucide-react';
import { Link } from 'react-router-dom';
import defaultCourseCover from '@/assets/courses';
import { useTop10Query, type Top10Item } from '@/features/discovery/api/discoveryApi';

function LeaderboardRankBadge({ rank }: { rank: number }) {
  if (rank === 1) {
    return (
      <span className="flex h-5 w-5 shrink-0 items-center justify-center rounded-md font-bold text-xs bg-amber-500/20 text-amber-500 border border-amber-500/40">
        <Crown className="h-3 w-3 fill-amber-400 text-amber-400" />
      </span>
    );
  }
  if (rank === 2) {
    return (
      <span className="flex h-5 w-5 shrink-0 items-center justify-center rounded-md font-bold text-xs bg-slate-400/20 text-slate-300 border border-slate-400/40">
        2
      </span>
    );
  }
  if (rank === 3) {
    return (
      <span className="flex h-5 w-5 shrink-0 items-center justify-center rounded-md font-bold text-xs bg-amber-700/20 text-amber-600 border border-amber-700/40">
        3
      </span>
    );
  }
  return (
    <span className="flex h-5 w-5 shrink-0 items-center justify-center font-semibold text-xs text-muted-foreground">
      {rank}
    </span>
  );
}

function LeaderboardRows({
  items,
  isLoading,
  formatMetric,
}: {
  items: Top10Item[];
  isLoading: boolean;
  formatMetric: (item: Top10Item) => string;
}) {
  if (isLoading) {
    return (
      <div className="space-y-2">
        {Array.from({ length: 5 }).map((_, idx) => (
          <div key={idx} className="h-9 rounded-xl bg-muted/40 animate-pulse" />
        ))}
      </div>
    );
  }

  if (items.length === 0) {
    return (
      <p className="py-8 text-center text-xs text-muted-foreground">
        Chưa có dữ liệu xếp hạng trong khoảng thời gian này.
      </p>
    );
  }

  return (
    <div className="space-y-1">
      {items.map((item, idx) => {
        const course = item.course;
        if (!course?.id) return null;
        const rank = item.rank ?? idx + 1;
        return (
          <div
            key={course.id}
            className="flex items-center justify-between gap-2.5 py-1.5 px-2 rounded-xl hover:bg-muted/40 transition-colors group"
          >
            <div className="flex items-center gap-2.5 min-w-0">
              <LeaderboardRankBadge rank={rank} />

              <div className="h-7 w-7 shrink-0 rounded-md overflow-hidden border border-border/60 bg-muted">
                <img
                  src={course.coverUrl || defaultCourseCover}
                  alt={course.name || ''}
                  onError={(e) => {
                    e.currentTarget.src = defaultCourseCover;
                  }}
                  className="h-full w-full object-cover"
                />
              </div>

              <div className="truncate min-w-0">
                <Link
                  to={`/courses/${course.id}`}
                  className="font-bold text-xs text-foreground group-hover:text-brand-orange transition-colors truncate block"
                >
                  {course.name}
                </Link>
                <p className="text-[11px] text-muted-foreground truncate">
                  {course.owner?.displayName || 'Tác giả'}
                </p>
              </div>
            </div>

            <span className="text-xs font-bold text-brand-orange shrink-0">
              {formatMetric(item)}
            </span>
          </div>
        );
      })}
    </div>
  );
}

export function LeaderboardSection() {
  const [windowPeriod, setWindowPeriod] = useState<'WEEK' | 'MONTH' | 'ALL_TIME'>('ALL_TIME');

  const nominationsQuery = useTop10Query('NOMINATIONS', windowPeriod);
  const learnersQuery = useTop10Query('LEARNERS', windowPeriod);
  const reviewsQuery = useTop10Query('REVIEWS', windowPeriod);

  return (
    <section className="space-y-4">
      {/* Header + Filter Tabs */}
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3 border-b border-border/60 pb-3">
        <div className="flex items-center gap-2.5">
          <span className="h-5 w-1 rounded-full bg-brand-orange" aria-hidden="true" />
          <h2 className="font-serif text-lg sm:text-xl font-bold tracking-tight text-foreground">
            BẢNG XẾP HẠNG <span className="sr-only">Bảng xếp hạng Top 10</span>
          </h2>
          <span className="text-xs text-muted-foreground hidden sm:inline ml-2 font-normal">
            Theo lượt đề cử, lượt học và đánh giá
          </span>
        </div>

        {/* Tab pills */}
        <div className="inline-flex items-center rounded-full border border-border bg-secondary/80 dark:bg-[#181820] p-1 text-xs gap-1">
          <button
            type="button"
            onClick={() => setWindowPeriod('WEEK')}
            className={`rounded-full px-3 py-1 font-semibold transition-all ${
              windowPeriod === 'WEEK'
                ? 'bg-brand-orange text-white shadow-xs'
                : 'text-muted-foreground hover:text-foreground'
            }`}
          >
            Tuần này
          </button>
          <button
            type="button"
            aria-label="Tháng"
            onClick={() => setWindowPeriod('MONTH')}
            className={`rounded-full px-3 py-1 font-semibold transition-all ${
              windowPeriod === 'MONTH'
                ? 'bg-brand-orange text-white shadow-xs'
                : 'text-muted-foreground hover:text-foreground'
            }`}
          >
            Tháng này
          </button>
          <button
            type="button"
            onClick={() => setWindowPeriod('ALL_TIME')}
            className={`rounded-full px-3 py-1 font-semibold transition-all ${
              windowPeriod === 'ALL_TIME'
                ? 'bg-brand-orange text-white shadow-xs'
                : 'text-muted-foreground hover:text-foreground'
            }`}
          >
            Toàn thời gian
          </button>
        </div>
      </div>

      {/* 3 Columns Grid */}
      <div className="grid grid-cols-1 md:grid-cols-3 gap-6">
        {/* Column 1: Top Đề cử */}
        <div className="rounded-2xl border border-border bg-card p-4 sm:p-5 shadow-xs space-y-3">
          <div className="flex items-center justify-between border-b border-border/60 pb-3">
            <div className="flex items-center gap-1.5 text-xs font-bold uppercase tracking-wider text-foreground">
              <Heart className="h-4 w-4 fill-red-500 text-red-500" />
              <span>TOP ĐỀ CỬ</span>
              <button type="button" aria-label="Đề cử" className="sr-only">Đề cử</button>
            </div>
            <span className="text-[11px] font-semibold text-muted-foreground uppercase tracking-wider">
              LƯỢT ĐỀ CỬ
            </span>
          </div>

          <LeaderboardRows
            items={nominationsQuery.data ?? []}
            isLoading={nominationsQuery.isLoading}
            formatMetric={(item) => `${(item.count ?? 0).toLocaleString('vi-VN')} đề cử`}
          />
        </div>

        {/* Column 2: Top Thịnh hành */}
        <div className="rounded-2xl border border-border bg-card p-4 sm:p-5 shadow-xs space-y-3">
          <div className="flex items-center justify-between border-b border-border/60 pb-3">
            <div className="flex items-center gap-1.5 text-xs font-bold uppercase tracking-wider text-foreground">
              <Flame className="h-4 w-4 fill-amber-500 text-amber-500" />
              <span>TOP THỊNH HÀNH</span>
            </div>
            <span className="text-[11px] font-semibold text-muted-foreground uppercase tracking-wider">
              HỌC VIÊN
            </span>
          </div>

          <LeaderboardRows
            items={learnersQuery.data ?? []}
            isLoading={learnersQuery.isLoading}
            formatMetric={(item) => `${(item.count ?? 0).toLocaleString('vi-VN')} học viên`}
          />
        </div>

        {/* Column 3: Top Đánh giá */}
        <div className="rounded-2xl border border-border bg-card p-4 sm:p-5 shadow-xs space-y-3">
          <div className="flex items-center justify-between border-b border-border/60 pb-3">
            <div className="flex items-center gap-1.5 text-xs font-bold uppercase tracking-wider text-foreground">
              <Star className="h-4 w-4 fill-amber-400 text-amber-400" />
              <span>TOP ĐÁNH GIÁ</span>
            </div>
            <span className="text-[11px] font-semibold text-muted-foreground uppercase tracking-wider">
              ĐÁNH GIÁ
            </span>
          </div>

          <LeaderboardRows
            items={reviewsQuery.data ?? []}
            isLoading={reviewsQuery.isLoading}
            formatMetric={(item) => {
              const avg = item.course?.ratingAvg;
              const cnt = item.count ?? item.course?.ratingCount ?? 0;
              return avg ? `⭐ ${avg.toFixed(1)} (${cnt})` : `${cnt} đánh giá`;
            }}
          />
        </div>
      </div>
    </section>
  );
}
