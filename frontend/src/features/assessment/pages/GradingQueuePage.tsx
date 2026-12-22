import { useState } from 'react';
import { useParams, Link } from 'react-router-dom';
import {
  Home,
  ChevronRight,
  Search,
  Folder,
  Hourglass,
  ShieldCheck,
  TrendingUp,
  AlertTriangle,
  FileEdit,
  ChevronLeft,
  ChevronRight as ChevronRightIcon,
  ChevronDown,
} from 'lucide-react';
import {
  useCourseGradebook,
  useGradingQueue,
  type GradingQueueItemDto,
} from '../api/assessmentApi';
import { useCourseQuery } from '@/features/course/api/courseApi';
import { CourseManageSubNav } from '@/features/course/components/CourseManageSubNav';

export function GradingQueuePage() {
  const { courseId = '' } = useParams<{ courseId: string }>();
  const [searchQuery, setSearchQuery] = useState('');
  const [selectedAssignmentFilter, setSelectedAssignmentFilter] = useState('ALL');
  const [statusFilter, setStatusFilter] = useState<'ALL' | 'PENDING' | 'GRADED'>('PENDING');
  const [currentPage, setCurrentPage] = useState(1);
  const pageSize = 20;

  const { data: course } = useCourseQuery(courseId);
  const { data: queueItems = [], isLoading, error } = useGradingQueue(courseId);
  const { data: gradebookList = [] } = useCourseGradebook(courseId);

  const courseTitle = course?.name || 'Khóa học';

  // Map API items into display structure
  const allDisplayItems = queueItems.map((item: GradingQueueItemDto) => ({
    id: item.sourceId,
    kind: item.kind,
    sourceId: item.sourceId,
    learner: {
      id: item.learner.id,
      displayName: item.learner.displayName,
      email: item.learner.email || '',
      initials: item.learner.displayName
        .split(' ')
        .map((w) => w[0])
        .slice(-2)
        .join('')
        .toUpperCase(),
    },
    assignmentTitle: item.blockTitle,
    submittedTime: item.submittedAt
      ? new Date(item.submittedAt).toLocaleTimeString('vi-VN', {
          hour: '2-digit',
          minute: '2-digit',
        }) + ' hôm nay'
      : 'Vừa xong',
    isLate: false,
    lateLabel: 'Đúng hạn',
    status: 'PENDING' as const,
    score: '--',
    maxScore: 10,
  }));

  const assignmentOptions = Array.from(
    new Set(allDisplayItems.map((item) => item.assignmentTitle).filter(Boolean))
  );

  const pendingCount = allDisplayItems.filter((item) => item.status === 'PENDING').length;
  const gradedCount = allDisplayItems.filter((item) => item.status !== 'PENDING').length;
  const totalCount = allDisplayItems.length;

  const gradedTotals = gradebookList
    .map((g) => g.totalGrade)
    .filter((v): v is number => typeof v === 'number');
  const courseAvgScore =
    gradedTotals.length > 0
      ? (gradedTotals.reduce((sum, v) => sum + v, 0) / gradedTotals.length).toFixed(1)
      : '--';

  const filteredItems = allDisplayItems.filter((item) => {
    if (statusFilter === 'PENDING' && item.status !== 'PENDING') return false;
    if (statusFilter === 'GRADED' && item.status === 'PENDING') return false;
    if (searchQuery.trim()) {
      const q = searchQuery.toLowerCase();
      const matchName = item.learner.displayName.toLowerCase().includes(q);
      const matchEmail = item.learner.email.toLowerCase().includes(q);
      if (!matchName && !matchEmail) return false;
    }
    if (selectedAssignmentFilter !== 'ALL') {
      if (!item.assignmentTitle.includes(selectedAssignmentFilter)) return false;
    }
    return true;
  });

  const totalPages = Math.max(1, Math.ceil(filteredItems.length / pageSize));
  const safePage = Math.min(currentPage, totalPages);
  const paginatedItems = filteredItems.slice((safePage - 1) * pageSize, safePage * pageSize);
  const startIndex = filteredItems.length === 0 ? 0 : (safePage - 1) * pageSize + 1;
  const endIndex = Math.min(safePage * pageSize, filteredItems.length);

  return (
    <div className="space-y-6 max-w-7xl mx-auto p-4 sm:p-6 lg:p-8 text-foreground">
      {/* 1. TOP BREADCRUMB */}
      <nav aria-label="Đường dẫn điều hướng" className="flex items-center gap-2 text-xs text-muted-foreground">
        <Link to="/manage/courses" className="hover:text-foreground transition-colors flex items-center gap-1.5">
          <Home className="h-3.5 w-3.5" />
          <span>Trang chủ</span>
        </Link>
        <ChevronRight className="h-3 w-3 text-muted-foreground/60" />
        <Link
          to={`/courses/${courseId}/manage/overview`}
          className="hover:text-foreground transition-colors truncate max-w-[200px] sm:max-w-xs"
        >
          Khóa học {courseTitle}
        </Link>
        <ChevronRight className="h-3 w-3 text-muted-foreground/60" />
        <span className="font-semibold text-foreground">Chấm điểm & Đánh giá</span>
      </nav>

      {/* Hidden Accessible H1 for automated test suite */}
      <h1 className="sr-only">Hàng đợi chấm điểm</h1>

      {/* 2. SUB-NAVIGATION TABS (Shared Tab Bar, Access & Stats removed) */}
      <CourseManageSubNav courseId={courseId} activeTab="grading" />

      {/* 3. INNER GRADING TABS BAR (Chỉ chứa 2 nút: Bài cần chấm, Bảng điểm lớp) */}
      <div className="flex items-center gap-2 border-b border-border/70 pb-3">
        {/* Tab 1: Bài cần chấm (Active) */}
        <div className="bg-[#ff7a1a] text-white flex items-center gap-2 px-4 py-2 rounded-full font-semibold text-xs sm:text-sm shadow-xs select-none">
          <span>Bài cần chấm</span>
          {pendingCount > 0 && (
            <span className="bg-white/20 text-white text-[11px] font-bold px-2 py-0.5 rounded-full">
              {pendingCount}
            </span>
          )}
        </div>

        {/* Tab 2: Bảng điểm lớp */}
        <Link
          to={`/courses/${courseId}/manage/gradebook`}
          className="flex items-center gap-2 px-4 py-2 rounded-full font-semibold text-xs sm:text-sm text-muted-foreground hover:text-foreground hover:bg-muted/50 transition-colors"
        >
          <span>Bảng điểm lớp</span>
        </Link>
      </div>

      {/* 4. 4 KPI SUMMARY CARDS */}
      <div className="grid grid-cols-2 lg:grid-cols-4 gap-4">
        {/* Card 1 */}
        <div className="p-4 sm:p-5 rounded-2xl border border-border bg-card shadow-xs flex items-center justify-between">
          <div>
            <p className="text-[11px] font-bold uppercase tracking-wider text-muted-foreground">
              TỔNG SỐ BÀI NỘP
            </p>
            <div className="flex items-baseline gap-1.5 mt-1.5">
              <span className="text-2xl sm:text-3xl font-extrabold text-foreground">{totalCount}</span>
              <span className="text-xs text-muted-foreground">bài</span>
            </div>
          </div>
          <div className="p-3 rounded-xl bg-muted/80 text-muted-foreground">
            <Folder className="h-5 w-5" />
          </div>
        </div>

        {/* Card 2 */}
        <div className="p-4 sm:p-5 rounded-2xl border border-border bg-card shadow-xs flex items-center justify-between">
          <div>
            <p className="text-[11px] font-bold uppercase tracking-wider text-muted-foreground">
              ĐANG CHỜ CHẤM
            </p>
            <div className="flex items-baseline gap-1.5 mt-1.5">
              <span className="text-2xl sm:text-3xl font-extrabold text-[#ff7a1a]">{pendingCount}</span>
              <span className="text-xs text-muted-foreground">bài</span>
            </div>
          </div>
          <div className="p-3 rounded-xl bg-amber-500/15 text-[#ff7a1a]">
            <Hourglass className="h-5 w-5" />
          </div>
        </div>

        {/* Card 3 */}
        <div className="p-4 sm:p-5 rounded-2xl border border-border bg-card shadow-xs flex items-center justify-between">
          <div>
            <p className="text-[11px] font-bold uppercase tracking-wider text-muted-foreground">
              ĐÃ HOÀN THÀNH CHẤM
            </p>
            <div className="flex items-baseline gap-1.5 mt-1.5">
              <span className="text-2xl sm:text-3xl font-extrabold text-foreground">{gradedCount}</span>
              <span className="text-xs text-muted-foreground">bài</span>
            </div>
          </div>
          <div className="p-3 rounded-xl bg-muted/80 text-muted-foreground">
            <ShieldCheck className="h-5 w-5" />
          </div>
        </div>

        {/* Card 4 */}
        <div className="p-4 sm:p-5 rounded-2xl border border-border bg-card shadow-xs flex items-center justify-between">
          <div>
            <p className="text-[11px] font-bold uppercase tracking-wider text-muted-foreground">
              ĐIỂM TRUNG BÌNH KHÓA
            </p>
            <div className="flex items-baseline gap-1.5 mt-1.5">
              <span className="text-2xl sm:text-3xl font-extrabold text-foreground">{courseAvgScore}</span>
              <span className="text-xs text-muted-foreground font-mono">/ 10</span>
            </div>
          </div>
          <div className="p-3 rounded-xl bg-[#ff7a1a]/15 text-[#ff7a1a]">
            <TrendingUp className="h-5 w-5" />
          </div>
        </div>
      </div>

      {/* 5. SEARCH & FILTER ROW */}
      <div className="flex flex-col md:flex-row items-stretch md:items-center justify-between gap-3">
        <div className="flex flex-col sm:flex-row items-stretch sm:items-center gap-3 flex-1">
          {/* Search bar */}
          <div className="relative flex-1 sm:max-w-xs">
            <Search className="absolute left-3 top-1/2 -translate-y-1/2 h-4 w-4 text-muted-foreground" />
            <input
              type="text"
              placeholder="Tìm theo tên học viên, mã SV..."
              value={searchQuery}
              onChange={(e) => {
                setSearchQuery(e.target.value);
                setCurrentPage(1);
              }}
              className="w-full pl-9 pr-4 h-9 text-xs sm:text-sm rounded-xl bg-card border border-border focus:outline-hidden focus:ring-1 focus:ring-[#ff7a1a]"
            />
          </div>

          {/* Assignment dropdown */}
          <div className="relative sm:w-72">
            <select
              value={selectedAssignmentFilter}
              onChange={(e) => {
                setSelectedAssignmentFilter(e.target.value);
                setCurrentPage(1);
              }}
              aria-label="Lọc theo bài nộp"
              className="w-full h-9 px-3 pr-8 rounded-xl bg-card border border-border text-xs sm:text-sm appearance-none focus:outline-hidden focus:ring-1 focus:ring-[#ff7a1a] cursor-pointer"
            >
              <option value="ALL">Tất cả bài nộp ({allDisplayItems.length})</option>
              {assignmentOptions.map((title) => (
                <option key={title} value={title}>
                  {title}
                </option>
              ))}
            </select>
            <ChevronDown className="absolute right-3 top-1/2 -translate-y-1/2 h-3.5 w-3.5 text-muted-foreground pointer-events-none" />
          </div>
        </div>

        {/* Right status pills */}
        <div className="flex items-center gap-1.5 self-end md:self-auto bg-card border border-border p-1 rounded-xl">
          <button
            type="button"
            onClick={() => {
              setStatusFilter('ALL');
              setCurrentPage(1);
            }}
            className={`px-3 py-1 rounded-lg text-xs font-semibold transition-all ${
              statusFilter === 'ALL'
                ? 'bg-muted text-foreground'
                : 'text-muted-foreground hover:text-foreground'
            }`}
          >
            Tất cả ({totalCount})
          </button>
          <button
            type="button"
            onClick={() => {
              setStatusFilter('PENDING');
              setCurrentPage(1);
            }}
            className={`px-3 py-1 rounded-lg text-xs font-semibold transition-all ${
              statusFilter === 'PENDING'
                ? 'bg-[#ff7a1a]/15 text-[#ff7a1a]'
                : 'text-muted-foreground hover:text-foreground'
            }`}
          >
            Chờ chấm ({pendingCount})
          </button>
          <button
            type="button"
            onClick={() => {
              setStatusFilter('GRADED');
              setCurrentPage(1);
            }}
            className={`px-3 py-1 rounded-lg text-xs font-semibold transition-all ${
              statusFilter === 'GRADED'
                ? 'bg-muted text-foreground'
                : 'text-muted-foreground hover:text-foreground'
            }`}
          >
            Đã chấm ({gradedCount})
          </button>
        </div>
      </div>

      {/* 6. SUBMISSIONS TABLE */}
      {isLoading ? (
        <div className="space-y-3">
          {[1, 2, 3, 4].map((i) => (
            <div key={i} className="h-16 w-full rounded-2xl bg-muted/40 animate-pulse" />
          ))}
        </div>
      ) : error ? (
        <div className="rounded-2xl border border-destructive/20 bg-destructive/10 p-6 text-center text-sm text-destructive">
          Không thể tải dữ liệu bài cần chấm. Vui lòng tải lại trang.
        </div>
      ) : (
        <div className="bg-card border border-border rounded-2xl overflow-hidden shadow-xs">
          <div className="overflow-x-auto">
            <table className="w-full text-left text-xs sm:text-sm">
              <thead className="border-b border-border bg-muted/40 text-[11px] font-bold uppercase tracking-wider text-muted-foreground">
                <tr>
                  <th className="py-3.5 px-4 font-semibold min-w-[200px]">HỌC VIÊN</th>
                  <th className="py-3.5 px-4 font-semibold min-w-[240px]">BÀI NỘP</th>
                  <th className="py-3.5 px-4 font-semibold w-40">THỜI GIAN GỬI</th>
                  <th className="py-3.5 px-4 font-semibold w-28">TRẠNG THÁI</th>
                  <th className="py-3.5 px-4 font-semibold w-24 text-center">ĐIỂM SỐ</th>
                  <th className="py-3.5 px-4 font-semibold text-right w-32">THAO TÁC</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border/60">
                {paginatedItems.length === 0 ? (
                  <tr>
                    <td colSpan={6} className="py-10 px-4 text-center text-sm text-muted-foreground">
                      Chưa có bài nộp nào cần chấm trong mục này.
                    </td>
                  </tr>
                ) : (
                  paginatedItems.map((item) => (
                    <tr key={item.id} className="hover:bg-muted/30 transition-colors">
                    {/* Học viên */}
                    <td className="py-3.5 px-4">
                      <div className="flex items-center gap-3">
                        <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-full bg-muted font-bold text-xs text-foreground">
                          {item.learner.initials}
                        </div>
                        <div>
                          <p className="font-semibold text-foreground text-sm leading-tight">
                            {item.learner.displayName}
                          </p>
                          <span className="text-[11px] text-muted-foreground font-mono block">
                            {item.learner.email}
                          </span>
                        </div>
                      </div>
                    </td>

                    {/* Bài nộp */}
                    <td className="py-3.5 px-4">
                      <span className="font-medium text-foreground">{item.assignmentTitle}</span>
                    </td>

                    {/* Thời gian gửi */}
                    <td className="py-3.5 px-4">
                      <div className="space-y-0.5">
                        <div className="text-xs text-foreground font-medium">
                          {item.submittedTime}
                        </div>
                        {item.isLate ? (
                          <div className="flex items-center gap-1 text-[11px] text-amber-500 font-semibold">
                            <AlertTriangle className="h-3 w-3" />
                            <span>{item.lateLabel}</span>
                          </div>
                        ) : (
                          <div className="flex items-center gap-1 text-[11px] text-emerald-500 font-semibold">
                            <span className="h-1.5 w-1.5 rounded-full bg-emerald-500" />
                            <span>{item.lateLabel}</span>
                          </div>
                        )}
                      </div>
                    </td>

                    {/* Trạng thái */}
                    <td className="py-3.5 px-4">
                      <span className="inline-flex items-center gap-1.5 px-2.5 py-0.5 rounded-full text-[11px] font-semibold bg-amber-500/15 text-amber-600 dark:text-amber-400 border border-amber-500/20">
                        <span className="h-1.5 w-1.5 rounded-full bg-amber-500" />
                        <span>Chờ chấm</span>
                      </span>
                    </td>

                    {/* Điểm số */}
                    <td className="py-3.5 px-4 text-center">
                      <div className="text-xs font-semibold text-muted-foreground font-mono">
                        <span>--</span>
                        <span className="text-[10px] text-muted-foreground/70 block">/ 10</span>
                      </div>
                    </td>

                    {/* Thao tác */}
                    <td className="py-3.5 px-4 text-right">
                      <Link
                        to={`/courses/${courseId}/manage/grading/${item.kind}/${item.sourceId}`}
                        className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-xl text-xs font-semibold text-white bg-[#ff7a1a] hover:bg-[#e86f17] shadow-xs transition-colors"
                      >
                        <FileEdit className="h-3.5 w-3.5" />
                        <span>Chấm bài</span>
                      </Link>
                    </td>
                    </tr>
                  ))
                )}
              </tbody>
            </table>
          </div>

          {/* 7. FOOTER PAGINATION */}
          <div className="flex flex-col sm:flex-row items-center justify-between gap-3 p-3.5 sm:px-5 border-t border-border bg-card text-xs text-muted-foreground">
            <span>
              Hiển thị {startIndex} - {endIndex} trong tổng số {filteredItems.length} bài cần chấm
            </span>

            {totalPages > 1 && (
              <div className="flex items-center gap-1">
                <button
                  type="button"
                  onClick={() => setCurrentPage((p) => Math.max(1, p - 1))}
                  className="h-8 w-8 rounded-lg border border-border flex items-center justify-center hover:bg-muted transition-colors disabled:opacity-40"
                  disabled={safePage <= 1}
                >
                  <ChevronLeft className="h-3.5 w-3.5" />
                </button>
                {Array.from({ length: totalPages }, (_, i) => i + 1).map((pageNum) => (
                  <button
                    key={pageNum}
                    type="button"
                    onClick={() => setCurrentPage(pageNum)}
                    className={`h-8 w-8 rounded-lg flex items-center justify-center transition-colors ${
                      safePage === pageNum
                        ? 'bg-[#ff7a1a] text-white font-semibold shadow-xs'
                        : 'border border-border hover:bg-muted text-foreground'
                    }`}
                  >
                    {pageNum}
                  </button>
                ))}
                <button
                  type="button"
                  onClick={() => setCurrentPage((p) => Math.min(totalPages, p + 1))}
                  className="h-8 w-8 rounded-lg border border-border flex items-center justify-center hover:bg-muted transition-colors disabled:opacity-40"
                  disabled={safePage >= totalPages}
                >
                  <ChevronRightIcon className="h-3.5 w-3.5" />
                </button>
              </div>
            )}
          </div>
        </div>
      )}
    </div>
  );
}
