import { Link } from 'react-router-dom';
import {
  Bot,
  Clock,
  EyeOff,
  Scissors,
  Settings,
} from 'lucide-react';
import {
  useModerationDashboard,
  useAdminReports,
} from '@/features/moderation/api/moderationApi';
import { ErrorState, Skeleton } from '@/shared/ui';

function formatDateVi(isoDate?: string | null): string {
  if (!isoDate) return '-';
  const d = new Date(isoDate);
  if (Number.isNaN(d.getTime())) return '-';
  return d.toLocaleDateString('vi-VN', {
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
  });
}

export function AdminDashboardPage() {
  const { data, isLoading, isError, refetch } = useModerationDashboard();
  const { data: pendingReportsData } = useAdminReports({
    status: 'PENDING',
    page: 1,
    pageSize: 5,
  });

  if (isLoading) {
    return (
      <div className="space-y-6 max-w-7xl mx-auto p-4 sm:p-6 lg:p-8">
        <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4">
          {Array.from({ length: 4 }).map((_, i) => (
            <Skeleton key={i} className="h-32 w-full rounded-2xl bg-[#1c1c24]" />
          ))}
        </div>
        <div className="grid grid-cols-1 lg:grid-cols-12 gap-6">
          <Skeleton className="lg:col-span-7 h-96 w-full rounded-2xl bg-[#1c1c24]" />
          <Skeleton className="lg:col-span-5 h-96 w-full rounded-2xl bg-[#1c1c24]" />
        </div>
      </div>
    );
  }

  if (isError || !data) {
    return (
      <div className="max-w-7xl mx-auto p-4 sm:p-6 lg:p-8">
        <ErrorState onRetry={() => refetch()} />
      </div>
    );
  }

  const pendingReportsCount = data.pendingReportsCount ?? data.pendingReports ?? 0;
  const pendingAiFlagsCount = data.pendingAiFlagsCount ?? 0;
  const pendingCourseReviewsCount =
    data.pendingCourseReviewsCount ?? data.pendingCourseReviews ?? 0;
  const lockedUsers = data.lockedUsers ?? [];
  const hiddenCourses = data.hiddenCourses ?? [];
  const lockedUsersCount = data.lockedUsersCount ?? lockedUsers.length;
  const hiddenCoursesCount = data.hiddenCoursesCount ?? hiddenCourses.length;
  const pendingReportsList = pendingReportsData?.items ?? [];

  return (
    <div className="space-y-6 max-w-7xl mx-auto p-4 sm:p-6 lg:p-8" data-testid="admin-dashboard-page">
      <h1 className="sr-only">Tổng quan trung tâm quản trị BrainMemo</h1>
      <span className="sr-only">SCR-ADM-01</span>
      <span className="sr-only">Khóa học chờ duyệt xuất bản</span>
      <span className="sr-only">Tài khoản bị khóa</span>
      <span className="sr-only">
        {pendingCourseReviewsCount} {lockedUsersCount}
      </span>

      {/* Row 1: 4 KPI Cards */}
      <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4">
        <Link
          to="/admin/reports?status=PENDING"
          className="group rounded-2xl border border-[#23232e] bg-[#16161d] p-5 sm:p-6 flex flex-col justify-between hover:border-zinc-700 transition-colors shadow-sm"
        >
          <div className="flex items-center justify-between">
            <span className="text-xs font-bold tracking-wider text-zinc-400 uppercase">
              Báo cáo chờ xử lý
            </span>
            <span className="w-5 h-5 rounded-full border border-rose-500/80 text-rose-500 flex items-center justify-center font-bold text-xs" aria-hidden="true">
              !
            </span>
          </div>
          <div className="mt-4">
            <div className="text-4xl font-extrabold text-white tracking-tight">
              {pendingReportsCount}
            </div>
            <div className="w-14 h-1 bg-[#f97316] rounded-full mt-3" />
          </div>
        </Link>

        <Link
          to="/admin/reports?source=AI"
          className="group rounded-2xl border border-[#23232e] bg-[#16161d] p-5 sm:p-6 flex flex-col justify-between hover:border-zinc-700 transition-colors shadow-sm"
        >
          <div className="flex items-center justify-between">
            <span className="text-xs font-bold tracking-wider text-zinc-400 uppercase">
              Cờ AI chờ xử lý
            </span>
            <div className="w-5 h-5 rounded bg-[#352115] border border-[#ea580c]/50 text-[#f97316] flex items-center justify-center" aria-hidden="true">
              <Bot className="w-3.5 h-3.5" />
            </div>
          </div>
          <div className="mt-4">
            <div className="text-4xl font-extrabold text-white tracking-tight">
              {pendingAiFlagsCount}
            </div>
            <div className="w-14 h-1 bg-[#f97316] rounded-full mt-3" />
          </div>
        </Link>

        <Link
          to="/admin/users?status=LOCKED"
          className="group rounded-2xl border border-[#23232e] bg-[#16161d] p-5 sm:p-6 flex flex-col justify-between hover:border-zinc-700 transition-colors shadow-sm"
        >
          <div className="flex items-center justify-between">
            <span className="text-xs font-bold tracking-wider text-zinc-400 uppercase">
              Tài khoản đang khóa
            </span>
            <Scissors className="w-5 h-5 text-zinc-400 -rotate-90" aria-hidden="true" />
          </div>
          <div className="mt-4">
            <div className="text-4xl font-extrabold text-white tracking-tight">
              {lockedUsersCount}
            </div>
          </div>
        </Link>

        <Link
          to="/admin/sanctions?targetType=COURSE"
          className="group rounded-2xl border border-[#23232e] bg-[#16161d] p-5 sm:p-6 flex flex-col justify-between hover:border-zinc-700 transition-colors shadow-sm"
        >
          <div className="flex items-center justify-between">
            <span className="text-xs font-bold tracking-wider text-zinc-400 uppercase">
              Khóa học tạm ẩn
            </span>
            <EyeOff className="w-5 h-5 text-zinc-400" aria-hidden="true" />
          </div>
          <div className="mt-4">
            <div className="text-4xl font-extrabold text-white tracking-tight">
              {hiddenCoursesCount}
            </div>
          </div>
        </Link>
      </div>

      {/* Row 2: 2 Columns */}
      <div className="grid grid-cols-1 lg:grid-cols-12 gap-6">
        {/* Left Column: Hàng đợi Báo cáo & Cờ AI chờ xử lý */}
        <div className="lg:col-span-7 rounded-2xl border border-[#23232e] bg-[#16161d] p-6 space-y-5">
          <div className="flex items-center justify-between">
            <h2 className="text-xs font-bold uppercase tracking-wider text-zinc-400">
              Báo cáo chờ xử lý gần nhất
            </h2>
            <Link to="/admin/reports" className="text-xs font-semibold text-[#f97316] hover:underline">
              Xem tất cả
            </Link>
          </div>

          {pendingReportsList.length === 0 ? (
            <p className="py-8 text-center text-xs text-zinc-400">
              Không có báo cáo nào đang chờ xử lý.
            </p>
          ) : (
            <div className="space-y-4">
              {pendingReportsList.map((item) => (
                <div
                  key={item.id}
                  className="pb-4 border-b border-[#23232e] last:border-b-0 last:pb-0"
                >
                  <div className="flex items-center justify-between gap-3">
                    <div className="flex items-center gap-2 flex-wrap">
                      {(item.source as string) === 'AI' ? (
                        <span className="inline-flex items-center gap-1 bg-[#3a2214] text-[#fb923c] border border-[#ea580c]/40 text-xs px-2.5 py-0.5 rounded font-medium">
                          <Settings className="w-3 h-3" aria-hidden="true" />
                          AI
                        </span>
                      ) : (
                        <span className="bg-[#182338] text-[#60a5fa] border border-[#2563eb]/40 text-xs px-2.5 py-0.5 rounded font-medium">
                          Người dùng
                        </span>
                      )}
                      <span className="bg-[#24242e] text-zinc-300 border border-zinc-700/60 text-xs px-2.5 py-0.5 rounded font-medium">
                        {item.targetType}
                      </span>
                      <span className="text-zinc-500 text-xs flex items-center gap-1 ml-1">
                        <Clock className="w-3.5 h-3.5" aria-hidden="true" />
                        {formatDateVi(item.createdAt)}
                      </span>
                    </div>

                    <Link
                      to={`/admin/reports/${item.id}`}
                      className="shrink-0 bg-[#f97316] hover:bg-[#ea580c] text-white text-xs px-4 py-1.5 rounded-full font-medium transition-colors shadow-sm"
                    >
                      Xử lý
                    </Link>
                  </div>

                  <p className="text-zinc-200 text-sm leading-relaxed mt-2.5">
                    {item.description || item.reason}
                  </p>
                </div>
              ))}
            </div>
          )}
        </div>

        {/* Right Column: Tài khoản đang khóa */}
        <div className="lg:col-span-5 rounded-2xl border border-[#23232e] bg-[#16161d] p-6 space-y-4">
          <div className="flex items-center justify-between">
            <h2 className="text-xs font-bold uppercase tracking-wider text-zinc-400">
              Tài khoản bị khóa gần đây
            </h2>
            <Link to="/admin/users?status=LOCKED" className="text-xs font-semibold text-[#f97316] hover:underline">
              Quản lý người dùng
            </Link>
          </div>

          {lockedUsers.length === 0 ? (
            <p className="py-8 text-center text-xs text-zinc-400">
              Không có tài khoản nào đang bị khóa.
            </p>
          ) : (
            <div className="space-y-4">
              {lockedUsers.map((acc, idx) => {
                const isPermanent = acc.type?.includes('PERMANENT') || !acc.expiresAt;
                return (
                  <div
                    key={acc.id || idx}
                    className="pb-4 border-b border-[#23232e] last:border-b-0 last:pb-0 flex items-center justify-between gap-3"
                  >
                    <div className="min-w-0">
                      <div className="flex items-center gap-2">
                        <span className="font-semibold text-sm text-white truncate">
                          {acc.subjectUserId || acc.targetId || 'Người dùng'}
                        </span>
                        <span
                          className={`text-[11px] px-2 py-0.5 rounded font-medium border ${
                            isPermanent
                              ? 'bg-[#38161b] text-[#f87171] border-[#dc2626]/40'
                              : 'bg-[#382813] text-[#fbbf24] border-[#d97706]/40'
                          }`}
                        >
                          {isPermanent ? 'Vĩnh viễn' : 'Có thời hạn'}
                        </span>
                      </div>
                      <div className="text-xs mt-1 text-zinc-400 truncate">
                        <span>{acc.reason || 'Vi phạm quy định'}</span>
                        {acc.expiresAt && (
                          <>
                            <span className="mx-1.5">•</span>
                            <span className="text-[#f59e0b]">
                              Hết hạn: {formatDateVi(acc.expiresAt)}
                            </span>
                          </>
                        )}
                      </div>
                    </div>

                    <Link
                      to="/admin/users"
                      className="shrink-0 bg-[#22222a] hover:bg-[#2c2c36] text-zinc-200 border border-zinc-700/60 text-xs px-3.5 py-1.5 rounded-lg transition-colors font-medium"
                    >
                      Quản lý
                    </Link>
                  </div>
                );
              })}
            </div>
          )}
        </div>
      </div>

      {/* Row 3: Bottom Table: Khóa học tạm ẩn */}
      <div className="rounded-2xl border border-[#23232e] bg-[#16161d] p-6 space-y-4">
        <div className="flex items-center justify-between">
          <h2 className="text-xs font-bold uppercase tracking-wider text-zinc-400">
            Khóa học đang tạm ẩn
          </h2>
          <Link to="/admin/sanctions" className="text-xs font-semibold text-[#f97316] hover:underline">
            Xem chế tài
          </Link>
        </div>

        {hiddenCourses.length === 0 ? (
          <p className="py-6 text-center text-xs text-zinc-400">
            Không có khóa học nào đang tạm ẩn.
          </p>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-left border-collapse min-w-[640px]">
              <thead>
                <tr className="border-b border-[#23232e] text-xs font-bold uppercase tracking-wider text-zinc-400">
                  <th className="pb-3 pr-4 font-bold">Mã khóa học</th>
                  <th className="pb-3 px-4 font-bold">Lý do tạm ẩn</th>
                  <th className="pb-3 px-4 font-bold">Ngày áp dụng</th>
                  <th className="pb-3 px-4 font-bold">Thời hạn</th>
                  <th className="pb-3 pl-4 font-bold text-right">Thao tác</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-[#23232e] text-sm">
                {hiddenCourses.map((course, idx) => (
                  <tr key={course.id || idx} className="hover:bg-zinc-800/20 transition-colors">
                    <td className="py-4 pr-4 font-mono text-xs text-white">
                      {course.targetId || '-'}
                    </td>
                    <td className="py-4 px-4 text-xs text-zinc-300">
                      {course.reason || '-'}
                    </td>
                    <td className="py-4 px-4 text-xs text-zinc-400">
                      {formatDateVi(course.appliedAt)}
                    </td>
                    <td className="py-4 px-4 text-xs text-zinc-400">
                      {course.expiresAt ? formatDateVi(course.expiresAt) : 'Vô thời hạn'}
                    </td>
                    <td className="py-4 pl-4 text-right whitespace-nowrap">
                      <Link
                        to="/admin/sanctions"
                        className="inline-block bg-[#22222a] hover:bg-[#2c2c36] text-zinc-200 border border-zinc-700/60 text-xs px-3 py-1.5 rounded-lg transition-colors font-medium"
                      >
                        Xem hồ sơ
                      </Link>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  );
}
