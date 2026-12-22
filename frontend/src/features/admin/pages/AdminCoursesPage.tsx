import * as React from 'react';
import { Link } from 'react-router-dom';
import {
  BookOpen,
  CheckCircle2,
  EyeOff,
  Globe,
  Lock,
  Search,
  XCircle,
} from 'lucide-react';
import { Skeleton, useToast } from '@/shared/ui';
import { useSearchCoursesQuery } from '@/features/discovery/api/discoveryApi';
import {
  useAdminCourseReviewQueue,
  useApproveCoursePublish,
  useRejectCoursePublish,
  useUnpublishCoursePublish,
} from '@/features/moderation/api/moderationApi';

interface AdminCourseRow {
  id: string;
  title: string;
  instructorName: string;
  accessMode: 'PUBLIC' | 'PRIVATE' | 'ONLY_ME';
  status: string;
  publishStatus: string;
  learnerCount: number;
  submittedAt?: string | null;
}

export function AdminCoursesPage() {
  const { pushToast } = useToast();
  const [search, setSearch] = React.useState('');
  const [publishFilter, setPublishFilter] = React.useState<string>('ALL');
  const [accessFilter, setAccessFilter] = React.useState<'ALL' | 'PUBLIC' | 'PRIVATE'>('ALL');
  const [rejectTargetId, setRejectTargetId] = React.useState<string | null>(null);
  const [rejectReason, setRejectReason] = React.useState('');

  const { data: reviewQueueData, isLoading: isQueueLoading } = useAdminCourseReviewQueue({
    page: 1,
    pageSize: 50,
  });
  const { data: discoveryData, isLoading: isDiscoveryLoading } = useSearchCoursesQuery({
    page: 1,
    pageSize: 50,
  });

  const approveMutation = useApproveCoursePublish();
  const rejectMutation = useRejectCoursePublish();
  const unpublishMutation = useUnpublishCoursePublish();

  const coursesList: AdminCourseRow[] = React.useMemo(() => {
    const map = new Map<string, AdminCourseRow>();

    for (const q of reviewQueueData?.items ?? []) {
      map.set(q.courseId, {
        id: q.courseId,
        title: q.name,
        instructorName: q.owner?.displayName || 'Tác giả',
        accessMode: (q.accessMode as 'PUBLIC' | 'PRIVATE' | 'ONLY_ME') || 'PUBLIC',
        status: q.publishStatus,
        publishStatus: q.publishStatus,
        learnerCount: 0,
        submittedAt: q.submittedForReviewAt,
      });
    }

    for (const c of discoveryData?.items ?? []) {
      if (!c.id) continue;
      const existing = map.get(c.id);
      if (existing) {
        existing.learnerCount = c.learnerCount ?? existing.learnerCount;
        existing.status = c.status || existing.status;
      } else {
        map.set(c.id, {
          id: c.id,
          title: c.name || 'Khóa học',
          instructorName: c.owner?.displayName || 'Tác giả',
          accessMode: (c.accessMode as 'PUBLIC' | 'PRIVATE' | 'ONLY_ME') || 'PUBLIC',
          status: c.status || 'UPDATING',
          publishStatus: 'PUBLISHED',
          learnerCount: c.learnerCount ?? 0,
          submittedAt: null,
        });
      }
    }

    return Array.from(map.values());
  }, [reviewQueueData, discoveryData]);

  const filteredCourses = React.useMemo(() => {
    return coursesList.filter((c) => {
      if (publishFilter !== 'ALL' && c.publishStatus !== publishFilter) return false;
      if (accessFilter !== 'ALL' && c.accessMode !== accessFilter) return false;
      if (search.trim()) {
        const q = search.toLowerCase();
        return (
          c.title.toLowerCase().includes(q) ||
          c.instructorName.toLowerCase().includes(q) ||
          c.id.toLowerCase().includes(q)
        );
      }
      return true;
    });
  }, [coursesList, publishFilter, accessFilter, search]);

  const handleApprove = async (courseId: string) => {
    try {
      await approveMutation.mutateAsync(courseId);
      pushToast({ title: 'Đã duyệt xuất bản khóa học', tone: 'success' });
    } catch {
      pushToast({ title: 'Không thể duyệt khóa học', tone: 'error' });
    }
  };

  const handleUnpublish = async (courseId: string) => {
    try {
      await unpublishMutation.mutateAsync(courseId);
      pushToast({ title: 'Đã gỡ xuất bản khóa học', tone: 'default' });
    } catch {
      pushToast({ title: 'Không thể gỡ xuất bản khóa học', tone: 'error' });
    }
  };

  const handleRejectSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!rejectTargetId || !rejectReason.trim()) return;
    try {
      await rejectMutation.mutateAsync({
        courseId: rejectTargetId,
        reason: rejectReason.trim(),
      });
      pushToast({ title: 'Đã từ chối duyệt khóa học', tone: 'default' });
      setRejectTargetId(null);
      setRejectReason('');
    } catch {
      pushToast({ title: 'Thao tác thất bại', tone: 'error' });
    }
  };

  const isLoading = isQueueLoading || isDiscoveryLoading;

  return (
    <div className="space-y-6 max-w-7xl mx-auto p-4 sm:p-6 lg:p-8 text-foreground">
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-4">
        <div>
          <h1 className="font-serif text-2xl sm:text-3xl font-bold text-white">
            Quản trị khóa học
          </h1>
          <p className="text-xs sm:text-sm text-zinc-400 mt-1">
            Danh sách khóa học thực tế và hàng đợi duyệt xuất bản trên hệ thống
          </p>
        </div>
      </div>

      {/* Filters */}
      <div className="rounded-2xl border border-[#23232e] bg-[#16161d] p-4 sm:p-5 space-y-4">
        <div className="relative max-w-md">
          <Search className="w-4 h-4 text-zinc-400 absolute left-3 top-2.5" />
          <input
            type="text"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            placeholder="Tìm theo tên khóa học, giảng viên..."
            className="w-full rounded-xl bg-[#181820] border border-zinc-800 pl-9 pr-4 py-2 text-xs text-white placeholder:text-zinc-500 focus:outline-none focus:border-[#f97316]"
          />
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <span className="text-xs font-bold uppercase tracking-wider text-zinc-400 mr-1">
            Kiểm duyệt:
          </span>
          {[
            { key: 'ALL', label: `Tất cả (${coursesList.length})` },
            {
              key: 'PENDING_APPROVAL',
              label: `Chờ duyệt (${coursesList.filter((c) => c.publishStatus === 'PENDING_APPROVAL').length})`,
            },
            {
              key: 'PUBLISHED',
              label: `Đã xuất bản (${coursesList.filter((c) => c.publishStatus === 'PUBLISHED').length})`,
            },
            {
              key: 'REJECTED',
              label: `Từ chối (${coursesList.filter((c) => c.publishStatus === 'REJECTED').length})`,
            },
          ].map((tab) => (
            <button
              key={tab.key}
              type="button"
              onClick={() => setPublishFilter(tab.key)}
              className={`px-3 py-1 rounded-lg text-xs font-medium transition-colors ${
                publishFilter === tab.key
                  ? 'bg-[#f97316] text-white'
                  : 'bg-[#181820] text-zinc-400 border border-zinc-800 hover:text-zinc-200'
              }`}
            >
              {tab.label}
            </button>
          ))}
        </div>

        <div className="flex flex-wrap items-center gap-2 pt-1 border-t border-[#23232e]">
          <span className="text-xs font-bold uppercase tracking-wider text-zinc-400 mr-1">
            Truy cập:
          </span>
          {(['ALL', 'PUBLIC', 'PRIVATE'] as const).map((mode) => (
            <button
              key={mode}
              type="button"
              onClick={() => setAccessFilter(mode)}
              className={`px-3 py-1 rounded-lg text-xs font-medium transition-colors ${
                accessFilter === mode
                  ? 'bg-[#24242e] text-white border border-zinc-700'
                  : 'bg-[#181820] text-zinc-400 border border-zinc-800 hover:text-zinc-200'
              }`}
            >
              {mode === 'ALL' ? 'Tất cả truy cập' : mode}
            </button>
          ))}
        </div>
      </div>

      {/* Table */}
      <div className="rounded-2xl border border-[#23232e] bg-[#16161d] overflow-hidden">
        {isLoading ? (
          <div className="p-6 space-y-3">
            {[1, 2, 3].map((i) => (
              <Skeleton key={i} className="h-14 w-full rounded-xl bg-[#1c1c24]" />
            ))}
          </div>
        ) : filteredCourses.length === 0 ? (
          <div className="p-12 text-center text-xs text-zinc-400">
            Không có khóa học nào phù hợp bộ lọc.
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-left border-collapse min-w-[900px]">
              <thead>
                <tr className="border-b border-[#23232e] text-[11px] font-bold uppercase tracking-wider text-zinc-400 bg-[#14141a]">
                  <th className="py-3 px-4">Khóa học</th>
                  <th className="py-3 px-4">Giảng viên</th>
                  <th className="py-3 px-4">Truy cập</th>
                  <th className="py-3 px-4">Trạng thái duyệt</th>
                  <th className="py-3 px-4">Học viên</th>
                  <th className="py-3 px-4 text-right">Thao tác</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-[#23232e] text-xs">
                {filteredCourses.map((c) => (
                  <tr key={c.id} className="hover:bg-zinc-800/20 transition-colors">
                    <td className="py-3.5 px-4">
                      <div className="flex items-center gap-3">
                        <div className="w-9 h-7 rounded bg-[#272733] flex items-center justify-center shrink-0">
                          <BookOpen className="w-3.5 h-3.5 text-[#f97316]" />
                        </div>
                        <Link
                          to={`/courses/${c.id}`}
                          className="font-semibold text-white hover:text-[#f97316] transition-colors"
                        >
                          {c.title}
                        </Link>
                      </div>
                    </td>
                    <td className="py-3.5 px-4 text-zinc-300">{c.instructorName}</td>
                    <td className="py-3.5 px-4">
                      {c.accessMode === 'PUBLIC' ? (
                        <span className="inline-flex items-center gap-1 text-emerald-400">
                          <Globe className="w-3 h-3" /> Public
                        </span>
                      ) : (
                        <span className="inline-flex items-center gap-1 text-purple-400">
                          <Lock className="w-3 h-3" /> {c.accessMode}
                        </span>
                      )}
                    </td>
                    <td className="py-3.5 px-4">
                      <span className="px-2 py-0.5 rounded-full bg-zinc-800 text-zinc-200 text-[11px]">
                        {c.publishStatus}
                      </span>
                    </td>
                    <td className="py-3.5 px-4 text-zinc-300">
                      {c.learnerCount.toLocaleString('vi-VN')}
                    </td>
                    <td className="py-3.5 px-4 text-right space-x-2 whitespace-nowrap">
                      {c.publishStatus === 'PENDING_APPROVAL' && (
                        <>
                          <button
                            type="button"
                            onClick={() => handleApprove(c.id)}
                            className="inline-flex items-center gap-1 px-2.5 py-1 rounded-lg bg-emerald-600 hover:bg-emerald-500 text-white font-semibold"
                          >
                            <CheckCircle2 className="w-3.5 h-3.5" />
                            <span>Duyệt</span>
                          </button>
                          <button
                            type="button"
                            onClick={() => setRejectTargetId(c.id)}
                            className="inline-flex items-center gap-1 px-2.5 py-1 rounded-lg bg-rose-600 hover:bg-rose-500 text-white font-semibold"
                          >
                            <XCircle className="w-3.5 h-3.5" />
                            <span>Từ chối</span>
                          </button>
                        </>
                      )}
                      {c.publishStatus === 'PUBLISHED' && (
                        <button
                          type="button"
                          onClick={() => handleUnpublish(c.id)}
                          className="inline-flex items-center gap-1 px-2.5 py-1 rounded-lg bg-zinc-800 hover:bg-zinc-700 text-zinc-200 font-medium"
                        >
                          <EyeOff className="w-3.5 h-3.5" />
                          <span>Gỡ xuất bản</span>
                        </button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {/* Reject Reason Box */}
      {rejectTargetId && (
        <form
          onSubmit={handleRejectSubmit}
          className="rounded-2xl border border-rose-500/40 bg-[#16161d] p-5 space-y-3"
        >
          <p className="text-sm font-bold text-white">Lý do từ chối duyệt khóa học</p>
          <textarea
            rows={2}
            value={rejectReason}
            onChange={(e) => setRejectReason(e.target.value)}
            placeholder="Nhập lý do từ chối..."
            className="w-full rounded-xl bg-[#181820] border border-zinc-800 p-3 text-xs text-white"
            required
          />
          <div className="flex justify-end gap-2">
            <button
              type="button"
              onClick={() => setRejectTargetId(null)}
              className="px-3 py-1.5 rounded-lg bg-zinc-800 text-xs text-zinc-300"
            >
              Hủy
            </button>
            <button
              type="submit"
              className="px-4 py-1.5 rounded-lg bg-rose-600 text-xs font-semibold text-white"
            >
              Xác nhận từ chối
            </button>
          </div>
        </form>
      )}
    </div>
  );
}
