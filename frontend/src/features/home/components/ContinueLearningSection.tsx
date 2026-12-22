import { Link } from 'react-router-dom';
import defaultCourseCover from '@/assets/courses';

export interface InProgressCourseItem {
  id: string;
  title: string;
  coverUrl?: string;
  progressPercent: number;
  currentLessonTitle?: string;
  totalChapters?: number;
}

export function ContinueLearningSection({
  courses = [],
}: {
  courses?: InProgressCourseItem[];
}) {
  if (!courses || courses.length === 0) return null;

  return (
    <section className="space-y-4">
      {/* Heading with orange indicator */}
      <div className="flex items-center justify-between border-b border-border/60 pb-3">
        <div className="flex items-center gap-2.5">
          <span className="h-5 w-1 rounded-full bg-brand-orange" aria-hidden="true" />
          <h2 className="font-serif text-lg sm:text-xl font-bold tracking-tight text-foreground">
            TIẾP TỤC HỌC <span className="sr-only">Đang học dở</span>
          </h2>
        </div>
      </div>

      {/* Horizontal Cards */}
      <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4">
        {courses.slice(0, 4).map((course) => (
          <div
            key={course.id}
            className="group flex flex-col justify-between rounded-2xl border border-border bg-card p-3.5 shadow-xs transition-all hover:border-brand-orange/40 hover:shadow-md"
          >
            <div>
              {/* Thumbnail Header */}
              <div className="relative aspect-video w-full overflow-hidden rounded-xl border border-border/50 mb-3 bg-muted">
                <img
                  src={course.coverUrl || defaultCourseCover}
                  alt={course.title}
                  onError={(e) => {
                    e.currentTarget.src = defaultCourseCover;
                  }}
                  className="h-full w-full object-cover transition-transform duration-300 group-hover:scale-105"
                />
              </div>

              {/* Course Title */}
              <h3 className="line-clamp-2 font-serif text-sm font-bold text-foreground group-hover:text-brand-orange transition-colors leading-snug">
                <Link to={`/courses/${course.id}`}>{course.title}</Link>
              </h3>

              {/* Lesson subtitle */}
              {course.currentLessonTitle && (
                <p className="line-clamp-1 text-xs text-muted-foreground mt-1 mb-2">
                  {course.currentLessonTitle}
                </p>
              )}
            </div>

            {/* Progress Bar & Percentage */}
            <div className="mt-auto pt-2 flex items-center gap-2.5">
              <div className="h-1.5 flex-1 overflow-hidden rounded-full bg-secondary">
                <div
                  className="h-full rounded-full bg-brand-orange transition-all duration-500"
                  style={{ width: `${course.progressPercent}%` }}
                />
              </div>
              <span className="text-xs font-semibold text-foreground/80 shrink-0">
                {course.progressPercent}%
              </span>
            </div>
          </div>
        ))}
      </div>
    </section>
  );
}
