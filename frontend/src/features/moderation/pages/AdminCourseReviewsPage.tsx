import { useState } from 'react';
import {
  BookOpen,
  CheckCircle2,
  Clock,
  ExternalLink,
  RotateCw,
  ShieldCheck,
  Undo2,
  XCircle,
} from 'lucide-react';
import { Link } from 'react-router-dom';
import { Button, EmptyState, ErrorState, Skeleton, useToast } from '@/shared/ui';
import {
  useAdminCourseReviewQueue,
  useApproveCoursePublish,
  useRejectCoursePublish,
  useUnpublishCoursePublish,
} from '../api/moderationApi';
import type { CourseReviewQueueItemDto } from '../types';

export function AdminCourseReviewsPage() {
  const { pushToast } = useToast();
  const [statusFilter, setStatusFilter] = useState<'PENDING_APPROVAL' | 'PUBLISHED' | 'REJECTED'>(
    'PENDING_APPROVAL'
  );
  const [page, setPage] = useState(1);
  const [rejectTarget, setRejectTarget] = useState<CourseReviewQueueItemDto | null>(null);
  const [rejectReason, setRejectReason] = useState('');

  const { data, isLoading, isFetching, isError, refetch } = useAdminCourseReviewQueue({
    status: statusFilter,
    page,
    pageSize: 20,
  });

  const approveMutation = useApproveCoursePublish();
  const rejectMutation = useRejectCoursePublish();
  const unpublishMutation = useUnpublishCoursePublish();

  const items = data?.items ?? [];
  const totalItems = data?.meta?.total ?? data?.totalCount ?? items.length;
  const totalPages = data?.meta?.totalPages ?? data?.totalPages ?? 1;

  const handleApprove = async (course: CourseReviewQueueItemDto) => {
    try {
      await approveMutation.mutateAsync(course.courseId);
      pushToast({
        title: `Đã phê duyệt xuất bản "${course.name}".`,
        tone: 'success',
      });
      refetch();
    } catch (err: any) {
      pushToast({
        title: err?.title ?? 'Không thể phê duyệt khóa học.',
        tone: 'error',
      });
    }
  };

  const handleUnpublish = async (course: CourseReviewQueueItemDto) => {
    try {
      await unpublishMutation.mutateAsync(course.courseId);
      pushToast({
        title: `Đã hủy xuất bản khóa học "${course.name}". Khóa học được chuyển về Bản nháp.`,
        tone: 'default',
      });
      refetch();
    } catch (err: any) {
      pushToast({
        title: err?.title ?? 'Không thể hủy xuất bản khóa học.',
        tone: 'error',
      });
    }
  };

  const handleRejectSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!rejectTarget || !rejectReason.trim()) return;

    try {
      await rejectMutation.mutateAsync({
        courseId: rejectTarget.courseId,
        reason: rejectReason.trim(),
      });
      pushToast({
        title: `Đã từ chối xuất bản "${rejectTarget.name}".`,
        tone: 'default',
      });
      setRejectTarget(null);
      setRejectReason('');
      refetch();
    } catch (err: any) {
      pushToast({
        title: err?.title ?? 'Không thể từ chối khóa học.',
        tone: 'error',
      });
    }
  };

  return (
    <div className="mx-auto max-w-6xl space-y-6 p-4 sm:p-6" data-testid="admin-course-reviews-page">
      {/* Page Header */}
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <h1 className="flex items-center gap-2.5 text-2xl font-bold tracking-tight text-white">
            <ShieldCheck className="h-7 w-7 text-orange-500" />
            Kiểm duyệt xuất bản khóa học
          </h1>
          <p className="mt-1 text-sm text-zinc-400">
            Xem xét và phê duyệt hoặc từ chối các khóa học trước khi được hiển thị công khai trên nền tảng.
          </p>
        </div>
        <Button
          size="sm"
          variant="outline"
          className="border-[#23232e] bg-[#181820] text-zinc-300 hover:bg-[#20202a] hover:text-white"
          onClick={() => refetch()}
          disabled={isLoading || isFetching}
        >
          <RotateCw className={`mr-2 h-4 w-4 ${isFetching ? 'animate-spin' : ''}`} />
          Làm mới
        </Button>
      </div>

      {/* Tabs Filter */}
      <div className="flex flex-wrap gap-2 border-b border-[#23232e] pb-3">
        {[
          { key: 'PENDING_APPROVAL', label: 'Chờ duyệt' },
          { key: 'PUBLISHED', label: 'Đã xuất bản' },
          { key: 'REJECTED', label: 'Đã từ chối' },
        ].map((tab) => {
          const isActive = statusFilter === tab.key;
          return (
            <Button
              key={tab.key}
              size="sm"
              variant={isActive ? 'primary' : 'outline'}
              className={
                isActive
                  ? 'bg-orange-600 text-white hover:bg-orange-700'
                  : 'border-[#23232e] bg-[#16161d] text-zinc-400 hover:bg-[#202029] hover:text-white'
              }
              onClick={() => {
                setStatusFilter(tab.key as any);
                setPage(1);
              }}
            >
              {tab.label}
              {isActive && totalItems !== undefined && (
                <span className="ml-1.5 rounded-full bg-white/20 px-1.5 py-0.2 text-[11px] font-bold">
                  {totalItems}
                </span>
              )}
            </Button>
          );
        })}
      </div>

      {/* Content List */}
      {isLoading ? (
        <div className="space-y-3">
          {[1, 2, 3].map((i) => (
            <Skeleton key={i} className="h-32 w-full rounded-2xl bg-[#1c1c24]" />
          ))}
        </div>
      ) : isError ? (
        <ErrorState
          title="Không thể tải hàng đợi kiểm duyệt khóa học"
          onRetry={() => refetch()}
        />
      ) : items.length === 0 ? (
        <EmptyState
          title="Không có khóa học nào trong danh sách này"
          description="Hiện tại không có khóa học nào ở trạng thái đã chọn."
          icon={<BookOpen className="h-10 w-10 text-zinc-500" />}
        />
      ) : (
        <div className="space-y-3">
          {items.map((item) => (
            <div
              key={item.courseId}
              className="flex flex-col justify-between gap-4 rounded-2xl border border-[#23232e] bg-[#16161d] p-5 shadow-sm transition-colors hover:border-zinc-700/80 sm:flex-row sm:items-center"
            >
              <div className="space-y-2 min-w-0 flex-1">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="text-base font-semibold text-white">{item.name}</span>
                  <span className="rounded-md border border-zinc-700 bg-zinc-800/80 px-2 py-0.5 text-[11px] font-medium text-zinc-300">
                    {item.accessMode}
                  </span>
                  {item.publishStatus === 'PENDING_APPROVAL' && (
                    <span className="inline-flex items-center gap-1 rounded-full border border-amber-500/30 bg-amber-500/10 px-2.5 py-0.5 text-xs font-semibold text-amber-400">
                      <Clock className="h-3.5 w-3.5" /> Chờ duyệt
                    </span>
                  )}
                  {item.publishStatus === 'PUBLISHED' && (
                    <span className="inline-flex items-center gap-1 rounded-full border border-emerald-500/30 bg-emerald-500/10 px-2.5 py-0.5 text-xs font-semibold text-emerald-400">
                      <CheckCircle2 className="h-3.5 w-3.5" /> Đã xuất bản
                    </span>
                  )}
                  {item.publishStatus === 'REJECTED' && (
                    <span className="inline-flex items-center gap-1 rounded-full border border-rose-500/30 bg-rose-500/10 px-2.5 py-0.5 text-xs font-semibold text-rose-400">
                      <XCircle className="h-3.5 w-3.5" /> Đã từ chối
                    </span>
                  )}
                </div>

                <div className="flex flex-wrap items-center gap-x-4 gap-y-1 text-xs text-zinc-400">
                  <p>
                    Giảng viên:{' '}
                    <span className="font-medium text-zinc-200">
                      {item.owner?.displayName || 'Giảng viên'}
                    </span>
                  </p>
                  {item.submittedForReviewAt && (
                    <p>
                      Gửi lúc:{' '}
                      <span className="text-zinc-300">
                        {new Date(item.submittedForReviewAt).toLocaleString('vi-VN')}
                      </span>
                    </p>
                  )}
                  <Link
                    to={`/courses/${item.courseId}/manage`}
                    target="_blank"
                    rel="noreferrer"
                    className="inline-flex items-center gap-1 font-medium text-orange-400 hover:text-orange-300 hover:underline"
                  >
                    Xem giáo trình <ExternalLink className="h-3 w-3" />
                  </Link>
                </div>

                {item.description && (
                  <p className="line-clamp-2 text-sm text-zinc-400">{item.description}</p>
                )}

                {item.rejectionReason && (
                  <div className="rounded-lg border border-rose-500/30 bg-rose-500/10 p-2.5 text-xs text-rose-300">
                    <span className="font-semibold">Lý do từ chối:</span> {item.rejectionReason}
                  </div>
                )}
              </div>

              {/* Action buttons when PENDING_APPROVAL */}
              {item.publishStatus === 'PENDING_APPROVAL' && (
                <div className="flex shrink-0 items-center gap-2 pt-2 sm:pt-0">
                  <Button
                    size="sm"
                    variant="outline"
                    className="border-rose-500/40 text-rose-400 hover:bg-rose-500/10 hover:text-rose-300"
                    disabled={rejectMutation.isPending || approveMutation.isPending}
                    onClick={() => {
                      setRejectTarget(item);
                      setRejectReason('');
                    }}
                  >
                    <XCircle className="mr-1.5 h-4 w-4" />
                    Từ chối
                  </Button>
                  <Button
                    size="sm"
                    className="bg-emerald-600 text-white hover:bg-emerald-700"
                    disabled={rejectMutation.isPending || approveMutation.isPending}
                    onClick={() => handleApprove(item)}
                  >
                    <CheckCircle2 className="mr-1.5 h-4 w-4" />
                    Phê duyệt xuất bản
                  </Button>
                </div>
              )}

              {/* Action button when PUBLISHED */}
              {item.publishStatus === 'PUBLISHED' && (
                <div className="flex shrink-0 items-center gap-2 pt-2 sm:pt-0">
                  <Button
                    size="sm"
                    variant="outline"
                    className="border-amber-500/40 text-amber-400 hover:bg-amber-500/10 hover:text-amber-300"
                    disabled={unpublishMutation.isPending}
                    onClick={() => handleUnpublish(item)}
                  >
                    <Undo2 className="mr-1.5 h-4 w-4" />
                    Hủy xuất bản
                  </Button>
                </div>
              )}
            </div>
          ))}
        </div>
      )}

      {/* Pagination */}
      {totalPages > 1 && (
        <div className="flex items-center justify-between border-t border-[#23232e] pt-4">
          <div className="text-xs text-zinc-400">
            Hiển thị {items.length} trên tổng số {totalItems} khóa học
          </div>
          <div className="flex items-center gap-2">
            <Button
              size="sm"
              variant="outline"
              className="border-[#23232e] bg-[#16161d] text-zinc-300"
              disabled={page <= 1}
              onClick={() => setPage((p) => Math.max(1, p - 1))}
            >
              Trang trước
            </Button>
            <span className="text-xs font-medium text-zinc-300">
              {page} / {totalPages}
            </span>
            <Button
              size="sm"
              variant="outline"
              className="border-[#23232e] bg-[#16161d] text-zinc-300"
              disabled={page >= totalPages}
              onClick={() => setPage((p) => Math.min(totalPages, p + 1))}
            >
              Trang sau
            </Button>
          </div>
        </div>
      )}

      {/* Reject Modal */}
      {rejectTarget && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/75 p-4 backdrop-blur-sm">
          <form
            onSubmit={handleRejectSubmit}
            className="w-full max-w-md space-y-4 rounded-2xl border border-[#23232e] bg-[#16161d] p-6 shadow-2xl text-zinc-100"
          >
            <h2 className="text-lg font-bold text-white">Từ chối xuất bản khóa học</h2>
            <p className="text-sm text-zinc-400">
              Khóa học: <span className="font-semibold text-zinc-200">{rejectTarget.name}</span>
            </p>
            <div className="space-y-1.5">
              <label className="text-sm font-medium text-zinc-300">
                Lý do từ chối (bắt buộc)
              </label>
              <textarea
                required
                rows={4}
                value={rejectReason}
                onChange={(e) => setRejectReason(e.target.value)}
                placeholder="Nhập lý do chi tiết để giảng viên chỉnh sửa..."
                className="w-full rounded-lg border border-[#2b2b38] bg-[#121217] p-3 text-sm text-white placeholder-zinc-500 focus:outline-none focus:ring-2 focus:ring-orange-500"
              />
            </div>
            <div className="flex justify-end gap-2 pt-2">
              <Button
                type="button"
                variant="outline"
                className="border-zinc-700 text-zinc-300 hover:bg-zinc-800"
                onClick={() => setRejectTarget(null)}
                disabled={rejectMutation.isPending}
              >
                Hủy
              </Button>
              <Button
                type="submit"
                variant="destructive"
                disabled={rejectMutation.isPending || !rejectReason.trim()}
              >
                {rejectMutation.isPending ? 'Đang gửi...' : 'Xác nhận từ chối'}
              </Button>
            </div>
          </form>
        </div>
      )}
    </div>
  );
}
