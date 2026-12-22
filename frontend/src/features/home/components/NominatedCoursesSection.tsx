import { Heart } from 'lucide-react';
import { Link } from 'react-router-dom';
import defaultCourseCover from '@/assets/courses';
import { useRecentNominationsQuery } from '@/features/discovery/api/discoveryApi';
import { useAuth } from '@/shared/hooks';

export function NominatedCoursesSection() {
  const { status, user } = useAuth();
  const isAuthenticated = status === 'authenticated' && Boolean(user);
  const { data: courses = [], isLoading } = useRecentNominationsQuery(5);

  return (
    <section className="space-y-4">
      {/* Header */}
      <div className="flex items-center gap-2.5 border-b border-border/60 pb-3">
        <span className="h-5 w-1 rounded-full bg-brand-orange" aria-hidden="true" />
        <h2 className="font-serif text-lg sm:text-xl font-bold tracking-tight text-foreground">
          MỚI ĐƯỢC ĐỀ CỬ
        </h2>
      </div>

      {/* Grid of up to 5 cards */}
      {isLoading ? (
        <div className="grid grid-cols-2 sm:grid-cols-3 md:grid-cols-4 lg:grid-cols-5 gap-4">
          {Array.from({ length: 5 }).map((_, idx) => (
            <div key={idx} className="h-56 rounded-2xl border border-border bg-card animate-pulse" />
          ))}
        </div>
      ) : courses.length === 0 ? (
        <div className="rounded-2xl border border-dashed border-border bg-card/50 p-6 text-center text-sm text-muted-foreground">
          Chưa có khóa học nào được đề cử gần đây.
        </div>
      ) : (
        <div className="grid grid-cols-2 sm:grid-cols-3 md:grid-cols-4 lg:grid-cols-5 gap-4">
          {courses.slice(0, 5).map((item) => (
            <div
              key={item.courseId}
              className="group flex flex-col justify-between rounded-2xl border border-border bg-card p-4 shadow-xs transition-all hover:border-brand-orange/40 hover:shadow-md"
            >
              <div>
                {/* Top Box containing course cover */}
                <div className="aspect-video w-full rounded-xl overflow-hidden border border-border/60 mb-3 bg-muted">
                  <img
                    src={item.courseCoverUrl || defaultCourseCover}
                    alt={item.courseName}
                    onError={(e) => {
                      e.currentTarget.src = defaultCourseCover;
                    }}
                    className="h-full w-full object-cover transition-transform duration-300 group-hover:scale-105"
                  />
                </div>

                {/* Title & Author */}
                <h3 className="line-clamp-2 font-serif text-xs sm:text-sm font-bold text-foreground group-hover:text-brand-orange transition-colors min-h-[2.5rem] leading-snug">
                  <Link to={`/courses/${item.courseId}`}>{item.courseName}</Link>
                </h3>

                <p className="mt-1 text-[11px] text-muted-foreground truncate">
                  {item.ownerDisplayName}
                </p>
              </div>

              {/* Bottom: Nomination count & Viewer status */}
              <div className="mt-3 pt-2.5 border-t border-border/60">
                <div className="flex items-center gap-1.5 text-xs font-bold text-red-500">
                  <Heart className="h-3.5 w-3.5 fill-red-500 text-red-500" />
                  <span>{item.nominationCount.toLocaleString('vi-VN')} đề cử</span>
                </div>
                <p className="mt-1 text-[11px] text-muted-foreground">
                  {!isAuthenticated
                    ? `${item.learnerCount.toLocaleString('vi-VN')} học viên`
                    : item.hasNominatedByViewer
                      ? 'Bạn đã đề cử khóa học này'
                      : 'Bạn chưa đề cử khóa học này'}
                </p>
              </div>
            </div>
          ))}
        </div>
      )}
    </section>
  );
}
