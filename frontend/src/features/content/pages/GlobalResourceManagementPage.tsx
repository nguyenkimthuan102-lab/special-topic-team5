import { useState, useMemo } from 'react';
import { useNavigate } from 'react-router-dom';
import { useQueries } from '@tanstack/react-query';
import {
  Search,
  ArrowRight,
  Globe,
  Lock,
  UserCheck,
  CheckCircle2,
} from 'lucide-react';
import { apiClient, queryKeys, unwrapApi } from '@/shared/api';
import { Input, Button } from '@/shared/ui';
import { useMyCoursesQuery } from '@/features/course/api/courseApi';
import type { ResourceDto } from '../api/contentApi';

interface CourseStorageItem {
  id: string;
  title: string;
  updatedAtText: string;
  chaptersCount: number;
  accessMode: 'PUBLIC' | 'PRIVATE' | 'ONLY_ME';
  filesCount: number;
  usedBytes: number;
  usedPercent: number;
}

const QUOTA_BYTES = 5 * 1024 * 1024 * 1024; // 5 GB

function formatStorageSize(bytes: number): string {
  if (bytes <= 0) return '0 B';
  if (bytes < 1024) return `${bytes} B`;
  const kb = bytes / 1024;
  if (kb < 1024) return `${kb.toFixed(1).replace('.', ',')} KB`;
  const mb = kb / 1024;
  if (mb < 1024) return `${mb.toFixed(1).replace('.', ',')} MB`;
  const gb = mb / 1024;
  return `${gb.toFixed(2).replace('.', ',')} GB`;
}

export function GlobalResourceManagementPage() {
  const navigate = useNavigate();
  const { data: myCourses } = useMyCoursesQuery({ relation: 'OWNED', pageSize: 50 });

  const [search, setSearch] = useState('');
  const [sortOrder, setSortOrder] = useState<'DESC' | 'ASC'>('DESC');
  const [page, setPage] = useState(1);

  const ownedItems = myCourses?.items ?? [];

  const resourceQueries = useQueries({
    queries: ownedItems
      .filter((c) => Boolean(c.id))
      .map((c) => {
        const courseId = c.id!;
        return {
          queryKey: queryKeys.content.resources(courseId),
          queryFn: async (): Promise<ResourceDto[]> => {
            return unwrapApi(
              apiClient.GET('/courses/{courseId}/resources', {
                params: { path: { courseId } },
              })
            );
          },
          staleTime: 30_000,
        };
      }),
  });

  const { coursesList, totalUsedBytes, kindBreakdown } = useMemo(() => {
    const kindTotals: Record<'VIDEO' | 'IMAGE' | 'AUDIO' | 'PDF' | 'ARCHIVE' | 'OTHER', number> = {
      VIDEO: 0,
      IMAGE: 0,
      AUDIO: 0,
      PDF: 0,
      ARCHIVE: 0,
      OTHER: 0,
    };

    let grandTotalBytes = 0;

    const perCourseRaw = ownedItems.map((course, idx) => {
      const resources = resourceQueries[idx]?.data ?? [];
      let courseBytes = 0;
      for (const res of resources) {
        const bytes = res.sizeBytes ?? 0;
        courseBytes += bytes;
        grandTotalBytes += bytes;
        const kind = (res.kind ?? 'OTHER') as keyof typeof kindTotals;
        if (kind in kindTotals) {
          kindTotals[kind] += bytes;
        } else {
          kindTotals.OTHER += bytes;
        }
      }

      const updatedDate = (course as any).updatedAt
        ? `Cập nhật ${new Date((course as any).updatedAt).toLocaleDateString('vi-VN')}`
        : 'Chưa cập nhật';

      return {
        id: course.id || '',
        title: course.name || 'Khóa học',
        updatedAtText: updatedDate,
        chaptersCount: (course as any).chapterCount ?? 0,
        accessMode: ((course.accessMode as 'PUBLIC' | 'PRIVATE' | 'ONLY_ME') || 'PUBLIC'),
        filesCount: resources.length,
        usedBytes: courseBytes,
      };
    });

    const list: CourseStorageItem[] = perCourseRaw.map((c) => ({
      ...c,
      usedPercent: grandTotalBytes > 0 ? Math.round((c.usedBytes / grandTotalBytes) * 100) : 0,
    }));

    const pct = (bytes: number) =>
      grandTotalBytes > 0 ? Number(((bytes / grandTotalBytes) * 100).toFixed(1)) : 0;

    return {
      coursesList: list,
      totalUsedBytes: grandTotalBytes,
      kindBreakdown: [
        { key: 'VIDEO', label: 'Video', color: '#ff7a1a', bytes: kindTotals.VIDEO, percent: pct(kindTotals.VIDEO) },
        { key: 'IMAGE', label: 'Hình ảnh', color: '#3b82f6', bytes: kindTotals.IMAGE, percent: pct(kindTotals.IMAGE) },
        { key: 'AUDIO', label: 'Tệp âm thanh', color: '#10b981', bytes: kindTotals.AUDIO, percent: pct(kindTotals.AUDIO) },
        { key: 'PDF', label: 'PDF & Ebook', color: '#8b5cf6', bytes: kindTotals.PDF, percent: pct(kindTotals.PDF) },
        { key: 'ARCHIVE', label: 'Tệp nén ZIP/RAR', color: '#ec4899', bytes: kindTotals.ARCHIVE, percent: pct(kindTotals.ARCHIVE) },
        { key: 'OTHER', label: 'Tệp định dạng khác', color: '#6b7280', bytes: kindTotals.OTHER, percent: pct(kindTotals.OTHER) },
      ],
    };
  }, [ownedItems, resourceQueries]);

  const filteredCourses = useMemo(() => {
    const result = coursesList.filter((c) =>
      c.title.toLowerCase().includes(search.trim().toLowerCase())
    );
    result.sort((a, b) =>
      sortOrder === 'DESC' ? b.usedBytes - a.usedBytes : a.usedBytes - b.usedBytes
    );
    return result;
  }, [coursesList, search, sortOrder]);

  const pageSize = 50;
  const totalPages = Math.max(1, Math.ceil(filteredCourses.length / pageSize));
  const safePage = Math.min(page, totalPages);
  const pagedCourses = filteredCourses.slice((safePage - 1) * pageSize, safePage * pageSize);

  const usedRatio = Math.min(1, totalUsedBytes / QUOTA_BYTES);
  const usedQuotaPercent = Math.round(usedRatio * 100);
  const remainingBytes = Math.max(0, QUOTA_BYTES - totalUsedBytes);

  const getAccessBadge = (mode: 'PUBLIC' | 'PRIVATE' | 'ONLY_ME') => {
    switch (mode) {
      case 'PUBLIC':
        return (
          <span className="inline-flex items-center gap-1 px-2.5 py-0.5 rounded-full text-xs font-medium bg-emerald-500/10 text-emerald-400 border border-emerald-500/30">
            <Globe className="h-3 w-3" />
            Public
          </span>
        );
      case 'PRIVATE':
        return (
          <span className="inline-flex items-center gap-1 px-2.5 py-0.5 rounded-full text-xs font-medium bg-muted/60 text-muted-foreground border border-border/70">
            <Lock className="h-3 w-3" />
            Private
          </span>
        );
      case 'ONLY_ME':
        return (
          <span className="inline-flex items-center gap-1 px-2.5 py-0.5 rounded-full text-xs font-medium bg-blue-500/10 text-blue-400 border border-blue-500/30">
            <UserCheck className="h-3 w-3" />
            Chỉ mình tôi
          </span>
        );
    }
  };

  return (
    <div className="min-h-screen bg-background text-foreground font-sans px-4 sm:px-8 py-8 space-y-8 max-w-7xl mx-auto">
      {/* 1. PAGE HEADER */}
      <div className="space-y-1">
        <h1 className="text-3xl font-serif font-bold text-foreground tracking-tight">
          Quản lý tài nguyên
        </h1>
        <p className="text-sm text-muted-foreground">
          Quản lý ảnh, video, âm thanh và tệp của các khóa học bạn tạo trên BrainMemo.
        </p>
      </div>

      {/* 2. CARD: PHÂN BỐ THEO LOẠI TÀI NGUYÊN */}
      <div className="rounded-2xl border border-border/80 bg-card p-6 shadow-sm">
        <h2 className="text-sm font-semibold text-foreground mb-6">
          Phân bố theo loại tài nguyên
        </h2>

        <div className="grid grid-cols-1 lg:grid-cols-12 gap-8 items-center">
          {/* Circular donut chart gauge */}
          <div className="lg:col-span-4 flex flex-col items-center justify-center">
            <div className="relative w-44 h-44 flex items-center justify-center">
              <svg className="w-full h-full transform -rotate-90" viewBox="0 0 100 100">
                <circle
                  cx="50"
                  cy="50"
                  r="40"
                  className="stroke-muted/40"
                  strokeWidth="8"
                  fill="transparent"
                />
                <circle
                  cx="50"
                  cy="50"
                  r="40"
                  className="stroke-[#ff7a1a]"
                  strokeWidth="8"
                  strokeDasharray="251.2"
                  strokeDashoffset={251.2 * (1 - usedRatio)}
                  strokeLinecap="round"
                  fill="transparent"
                />
              </svg>

              {/* Center text */}
              <div className="absolute inset-0 flex flex-col items-center justify-center text-center">
                <span className="text-2xl font-bold font-serif text-foreground">
                  {formatStorageSize(totalUsedBytes)}
                </span>
                <span className="text-xs text-muted-foreground font-medium">
                  {usedQuotaPercent}% đã dùng
                </span>
                <span className="text-[11px] text-muted-foreground/60">
                  Tổng số: 5,0 GB
                </span>
              </div>
            </div>

            {/* Bottom green pill */}
            <div className="mt-4 inline-flex items-center gap-1.5 px-3 py-1 rounded-full text-xs font-medium text-emerald-400 bg-emerald-500/10 border border-emerald-500/30">
              <CheckCircle2 className="h-3.5 w-3.5" />
              <span>Còn trống {formatStorageSize(remainingBytes)}</span>
            </div>
          </div>

          {/* Segmented bar and legend */}
          <div className="lg:col-span-8 space-y-6">
            {/* Multi-segment progress bar */}
            <div className="h-4 w-full rounded-full bg-muted/40 flex overflow-hidden">
              {kindBreakdown.map(
                (item) =>
                  item.percent > 0 && (
                    <div
                      key={item.key}
                      style={{ width: `${item.percent}%`, backgroundColor: item.color }}
                      title={`${item.label}: ${item.percent}%`}
                    />
                  )
              )}
            </div>

            {/* Category legends grid */}
            <div className="grid grid-cols-2 sm:grid-cols-3 gap-y-4 gap-x-6">
              {kindBreakdown.map((item) => (
                <div key={item.key} className="space-y-1">
                  <div className="flex items-center gap-2">
                    <span
                      className="h-2.5 w-2.5 rounded-full"
                      style={{ backgroundColor: item.color }}
                    />
                    <span className="text-xs font-medium text-foreground">{item.label}</span>
                  </div>
                  <div className="text-xs text-muted-foreground pl-4.5">
                    {formatStorageSize(item.bytes)} · {item.percent}%
                  </div>
                </div>
              ))}
            </div>
          </div>
        </div>
      </div>

      {/* 3. SECTION: DUNG LƯỢNG THEO KHÓA HỌC */}
      <div className="space-y-4">
        <div className="flex items-center gap-2">
          <div className="h-5 w-1 bg-[#ff7a1a] rounded-full" />
          <h2 className="text-base font-serif font-bold text-foreground">
            Dung lượng theo khóa học
          </h2>
        </div>

        {/* Search & Sort Bar */}
        <div className="flex flex-col sm:flex-row items-stretch sm:items-center justify-between gap-3">
          <div className="relative flex-1 max-w-md">
            <Search className="absolute left-3.5 top-1/2 -translate-y-1/2 h-4 w-4 text-muted-foreground" />
            <Input
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Tìm khóa học theo tiêu đề..."
              className="pl-10 h-10 rounded-xl bg-card border-border/80 text-xs text-foreground placeholder:text-muted-foreground/60"
            />
          </div>

          <div className="flex items-center gap-2 shrink-0">
            <span className="text-xs text-muted-foreground whitespace-nowrap">Sắp xếp:</span>
            <select
              value={sortOrder}
              onChange={(e) => setSortOrder(e.target.value as 'DESC' | 'ASC')}
              className="h-10 px-3 rounded-xl bg-card border border-border/80 text-xs text-foreground outline-none cursor-pointer"
            >
              <option value="DESC">Dung lượng giảm dần</option>
              <option value="ASC">Dung lượng tăng dần</option>
            </select>
          </div>
        </div>

        {/* Course Storage Table */}
        <div className="rounded-2xl border border-border/80 bg-card overflow-hidden shadow-sm">
          <div className="overflow-x-auto">
            <table className="w-full text-left border-collapse text-xs">
              <thead>
                <tr className="border-b border-border/70 text-muted-foreground font-semibold uppercase text-[11px] tracking-wider bg-muted/20">
                  <th className="py-3.5 px-6">KHÓA HỌC</th>
                  <th className="py-3.5 px-6">QUYỀN TRUY CẬP</th>
                  <th className="py-3.5 px-6">SỐ TỆP</th>
                  <th className="py-3.5 px-6">DUNG LƯỢNG SỬ DỤNG</th>
                  <th className="py-3.5 px-6 text-right">THAO TÁC</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-border/60">
                {pagedCourses.length === 0 ? (
                  <tr>
                    <td colSpan={5} className="py-12 text-center text-muted-foreground text-xs">
                      Bạn chưa có khóa học nào hoặc không tìm thấy khóa học phù hợp.
                    </td>
                  </tr>
                ) : (
                  pagedCourses.map((c) => (
                    <tr key={c.id} className="hover:bg-muted/15 transition-colors">
                      {/* Course info */}
                      <td className="py-4 px-6">
                        <div className="flex items-center gap-3">
                          <div className="h-10 w-10 rounded-xl bg-gradient-to-br from-[#1e232e] to-[#2a303c] border border-border/80 flex items-center justify-center shrink-0 overflow-hidden shadow-2xs">
                            <span className="text-base font-bold text-[#ff7a1a]">
                              {c.title.charAt(0)}
                            </span>
                          </div>
                          <div>
                            <div className="font-semibold text-foreground text-xs hover:text-[#ff7a1a] transition-colors cursor-pointer">
                              {c.title}
                            </div>
                            <div className="text-[11px] text-muted-foreground mt-0.5">
                              {c.updatedAtText}
                              {c.chaptersCount > 0 ? ` · ${c.chaptersCount} chương` : ''}
                            </div>
                          </div>
                        </div>
                      </td>

                      {/* Access Mode */}
                      <td className="py-4 px-6">
                        {getAccessBadge(c.accessMode)}
                      </td>

                      {/* Files Count */}
                      <td className="py-4 px-6 text-foreground font-medium">
                        {c.filesCount} tệp
                      </td>

                      {/* Storage used + progress bar */}
                      <td className="py-4 px-6">
                        <div className="space-y-1.5 min-w-[140px] max-w-[200px]">
                          <div className="flex items-center gap-2">
                            <span className="font-bold text-[#ff7a1a] text-xs">
                              {formatStorageSize(c.usedBytes)}
                            </span>
                            <span className="text-[11px] text-muted-foreground">
                              {c.usedPercent}% tổng dùng
                            </span>
                          </div>
                          <div className="h-1.5 w-full bg-muted/60 rounded-full overflow-hidden">
                            <div
                              style={{ width: `${c.usedPercent}%` }}
                              className="h-full bg-[#ff7a1a] rounded-full"
                            />
                          </div>
                        </div>
                      </td>

                      {/* Action */}
                      <td className="py-4 px-6 text-right">
                        <button
                          type="button"
                          onClick={() => navigate(`/courses/${c.id}/manage/resources`)}
                          className="inline-flex items-center gap-1 text-xs text-[#ff7a1a] hover:text-[#ff7a1a]/80 font-medium transition-colors cursor-pointer"
                        >
                          <span>Xem chi tiết</span>
                          <ArrowRight className="h-3.5 w-3.5" />
                        </button>
                      </td>
                    </tr>
                  ))
                )}
              </tbody>
            </table>
          </div>

          {/* Pagination Footer */}
          <div className="px-6 py-3 border-t border-border/70 flex items-center justify-between text-xs text-muted-foreground bg-muted/10">
            <span>
              Hiển thị {pagedCourses.length} trong tổng số {filteredCourses.length} khóa học
            </span>
            <div className="flex items-center gap-1">
              <Button
                variant="outline"
                size="sm"
                disabled={safePage <= 1}
                onClick={() => setPage((p) => Math.max(1, p - 1))}
                className="h-8 w-8 p-0"
              >
                &lt;
              </Button>
              <span className="h-8 w-8 flex items-center justify-center rounded-lg bg-[#ff7a1a] text-white font-semibold text-xs">
                {safePage}
              </span>
              <Button
                variant="outline"
                size="sm"
                disabled={safePage >= totalPages}
                onClick={() => setPage((p) => Math.min(totalPages, p + 1))}
                className="h-8 w-8 p-0"
              >
                &gt;
              </Button>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}
