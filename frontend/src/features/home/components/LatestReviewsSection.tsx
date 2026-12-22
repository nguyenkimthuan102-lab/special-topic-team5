import { Star, ChevronRight, BookOpen } from 'lucide-react';
import { Link } from 'react-router-dom';
import { useLatestReviewsQuery } from '@/features/discovery/api/discoveryApi';

const AVATAR_BG_COLORS = [
  'bg-amber-600',
  'bg-blue-600',
  'bg-emerald-600',
  'bg-purple-600',
  'bg-rose-600',
  'bg-sky-600',
];

function getInitials(name: string): string {
  const parts = name.trim().split(/\s+/).filter(Boolean);
  if (parts.length === 0) return 'HV';
  if (parts.length === 1) return parts[0]!.slice(0, 2).toUpperCase();
  return `${parts[0]![0] ?? ''}${parts[parts.length - 1]![0] ?? ''}`.toUpperCase();
}

function formatReviewTime(isoDate: string): string {
  const d = new Date(isoDate);
  if (Number.isNaN(d.getTime())) return '';
  return d.toLocaleDateString('vi-VN', {
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
  });
}

export function LatestReviewsSection() {
  const { data: reviews = [], isLoading } = useLatestReviewsQuery(6);

  return (
    <section className="space-y-4">
      {/* Header */}
      <div className="flex items-center gap-2.5 border-b border-border/60 pb-3">
        <span className="h-5 w-1 rounded-full bg-brand-orange" aria-hidden="true" />
        <h2 className="font-serif text-lg sm:text-xl font-bold tracking-tight text-foreground">
          ĐÁNH GIÁ MỚI NHẤT
        </h2>
      </div>

      {/* Grid */}
      {isLoading ? (
        <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
          {Array.from({ length: 4 }).map((_, idx) => (
            <div key={idx} className="h-36 rounded-2xl border border-border bg-card animate-pulse" />
          ))}
        </div>
      ) : reviews.length === 0 ? (
        <div className="rounded-2xl border border-dashed border-border bg-card/50 p-6 text-center text-sm text-muted-foreground">
          Chưa có đánh giá nào từ học viên.
        </div>
      ) : (
        <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
          {reviews.slice(0, 6).map((rev, idx) => {
            const bgColor = AVATAR_BG_COLORS[idx % AVATAR_BG_COLORS.length];
            return (
              <div
                key={rev.reviewId}
                className="flex flex-col justify-between rounded-2xl border border-border bg-card p-4 sm:p-5 shadow-xs transition-all hover:border-brand-orange/40 hover:shadow-md"
              >
                <div>
                  {/* User header */}
                  <div className="flex items-center justify-between">
                    <div className="flex items-center gap-3">
                      {rev.reviewerAvatarUrl ? (
                        <img
                          src={rev.reviewerAvatarUrl}
                          alt={rev.reviewerDisplayName}
                          className="h-8 w-8 rounded-full object-cover border border-border"
                        />
                      ) : (
                        <div
                          className={`flex h-8 w-8 items-center justify-center rounded-full text-xs font-bold text-white ${bgColor}`}
                        >
                          {getInitials(rev.reviewerDisplayName)}
                        </div>
                      )}
                      <div>
                        <p className="font-bold text-xs sm:text-sm text-foreground">
                          {rev.reviewerDisplayName}
                        </p>
                        <p className="text-[11px] text-muted-foreground">
                          {formatReviewTime(rev.createdAt)}
                        </p>
                      </div>
                    </div>

                    {/* Stars and Score */}
                    <div className="flex items-center gap-1.5">
                      <div className="flex items-center gap-0.5 text-amber-400">
                        {Array.from({ length: 5 }).map((_, i) => (
                          <Star
                            key={i}
                            className={`h-3.5 w-3.5 ${
                              i < Math.floor(rev.rating)
                                ? 'fill-amber-400 text-amber-400'
                                : 'text-muted-foreground/30'
                            }`}
                          />
                        ))}
                      </div>
                      <span className="text-xs font-bold text-foreground">
                        {rev.rating.toFixed(1)}
                      </span>
                    </div>
                  </div>

                  {/* Quote text */}
                  <p className="my-3 text-xs text-foreground/90 leading-relaxed italic line-clamp-3">
                    {rev.commentText ? `"${rev.commentText}"` : 'Học viên đã chấm điểm cho khóa học này.'}
                  </p>
                </div>

                {/* Course Link Footer */}
                <div className="mt-2 pt-2.5 border-t border-border/60 flex items-center justify-between text-xs">
                  <div className="flex items-center gap-1.5 text-muted-foreground truncate mr-2">
                    <BookOpen className="h-3 w-3 shrink-0" />
                    <span className="truncate">{rev.courseName}</span>
                  </div>
                  <Link
                    to={`/courses/${rev.courseId}`}
                    className="flex items-center gap-0.5 font-semibold text-brand-orange hover:underline shrink-0"
                  >
                    <span>Xem khóa học</span>
                    <ChevronRight className="h-3.5 w-3.5" />
                  </Link>
                </div>
              </div>
            );
          })}
        </div>
      )}
    </section>
  );
}
