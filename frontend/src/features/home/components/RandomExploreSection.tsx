import { useState } from 'react';
import { RefreshCw, Users, Star, Globe, Lock } from 'lucide-react';
import { Link } from 'react-router-dom';
import defaultCourseCover from '@/assets/courses';
import type { CourseCard } from '@/features/discovery/api/discoveryApi';

const TAG_COLOR_CLASSES = [
  'bg-amber-500/15 text-amber-500 border border-amber-500/30',
  'bg-emerald-500/15 text-emerald-400 border border-emerald-500/30',
  'bg-brand-orange/15 text-brand-orange border border-brand-orange/30',
  'bg-blue-500/15 text-blue-400 border border-blue-500/30',
  'bg-purple-500/15 text-purple-400 border border-purple-500/30',
  'bg-teal-500/15 text-teal-400 border border-teal-500/30',
  'bg-pink-500/15 text-pink-400 border border-pink-500/30',
];

export function RandomExploreSection({
  courses = [],
  isLoading = false,
  onRefresh,
}: {
  courses?: CourseCard[];
  isLoading?: boolean;
  onRefresh?: () => void;
}) {
  const [isRotating, setIsRotating] = useState(false);

  const handleRefresh = () => {
    setIsRotating(true);
    onRefresh?.();
    setTimeout(() => setIsRotating(false), 400);
  };

  return (
    <section className="space-y-4">
      {/* Header */}
      <div className="flex items-center justify-between border-b border-border/60 pb-3">
        <div className="flex items-center gap-2.5">
          <span className="h-5 w-1 rounded-full bg-brand-orange" aria-hidden="true" />
          <h2 className="font-serif text-lg sm:text-xl font-bold tracking-tight text-foreground">
            KHÁM PHÁ NGẪU NHIÊN <span className="sr-only">Đề xuất cho bạn</span>
          </h2>
        </div>

        <button
          type="button"
          onClick={handleRefresh}
          className="flex items-center gap-1.5 rounded-full border border-border bg-secondary/80 hover:bg-secondary px-3 py-1 text-xs font-semibold text-foreground transition-colors"
        >
          <RefreshCw className={`h-3.5 w-3.5 ${isRotating ? 'animate-spin text-brand-orange' : ''}`} />
          <span>Làm mới danh sách</span>
        </button>
      </div>

      {/* Grid of up to 10 vertical cards */}
      {isLoading ? (
        <div className="grid grid-cols-2 sm:grid-cols-3 md:grid-cols-4 lg:grid-cols-5 gap-4">
          {Array.from({ length: 5 }).map((_, idx) => (
            <div key={idx} className="h-56 rounded-2xl border border-border bg-card animate-pulse" />
          ))}
        </div>
      ) : courses.length === 0 ? (
        <div className="rounded-2xl border border-dashed border-border bg-card/50 p-6 text-center text-sm text-muted-foreground">
          Chưa có khóa học nào để đề xuất.
        </div>
      ) : (
        <div className="grid grid-cols-2 sm:grid-cols-3 md:grid-cols-4 lg:grid-cols-5 gap-4">
          {courses.slice(0, 10).map((item, idx) => {
            const firstTag = item.tags?.[0] || (item.status === 'COMPLETED' ? 'Hoàn thành' : 'Đang cập nhật');
            const tagClass = TAG_COLOR_CLASSES[idx % TAG_COLOR_CLASSES.length];
            const isPublic = item.accessMode !== 'PRIVATE';

            return (
              <div
                key={item.id}
                className="group flex flex-col justify-between rounded-2xl border border-border bg-card p-4 shadow-xs transition-all hover:border-brand-orange/40 hover:shadow-md"
              >
                <div>
                  {/* Top Row: Tag badge + Access badge */}
                  <div className="flex items-center justify-between gap-1 text-[10px]">
                    <span className={`rounded-md px-1.5 py-0.5 font-semibold truncate max-w-[110px] ${tagClass}`}>
                      {firstTag}
                    </span>

                    <span className="inline-flex items-center gap-1 rounded-md bg-secondary/60 px-1 py-0.5 text-muted-foreground shrink-0">
                      {isPublic ? (
                        <>
                          <Globe className="h-2.5 w-2.5" />
                          <span>Public</span>
                        </>
                      ) : (
                        <>
                          <Lock className="h-2.5 w-2.5" />
                          <span>Riêng tư</span>
                        </>
                      )}
                    </span>
                  </div>

                  {/* Center course cover thumbnail */}
                  <div className="my-2.5 aspect-video w-full rounded-xl overflow-hidden border border-border/60 bg-muted">
                    <img
                      src={item.coverUrl || defaultCourseCover}
                      alt={item.name || ''}
                      onError={(e) => {
                        e.currentTarget.src = defaultCourseCover;
                      }}
                      className="h-full w-full object-cover transition-transform duration-300 group-hover:scale-105"
                    />
                  </div>

                  {/* Title & Author */}
                  <h3 className="line-clamp-2 font-serif text-xs sm:text-sm font-bold text-foreground group-hover:text-brand-orange transition-colors min-h-[2.5rem] leading-snug">
                    <Link to={`/courses/${item.id}`}>{item.name}</Link>
                  </h3>

                  <p className="mt-1 text-[11px] text-muted-foreground truncate">
                    {item.owner?.displayName || 'Tác giả'}
                  </p>
                </div>

                {/* Bottom Row: Learners & Rating/Reviews */}
                <div className="mt-3 flex items-center justify-between border-t border-border/60 pt-2 text-[11px] text-muted-foreground">
                  <span className="flex items-center gap-1">
                    <Users className="h-3 w-3" />
                    <span>{(item.learnerCount ?? 0).toLocaleString('vi-VN')}</span>
                  </span>
                  <span className="flex items-center gap-1">
                    <Star className="h-3 w-3 text-amber-400" />
                    <span>{item.ratingAvg ? item.ratingAvg.toFixed(1) : `${item.ratingCount ?? 0} đg`}</span>
                  </span>
                </div>
              </div>
            );
          })}
        </div>
      )}
    </section>
  );
}
