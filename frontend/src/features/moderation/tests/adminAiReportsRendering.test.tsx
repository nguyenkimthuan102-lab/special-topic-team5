import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { http, HttpResponse } from 'msw';
import { afterEach, describe, expect, it } from 'vitest';
import { server } from '../../../../mocks/server';
import { clearAccessToken, setAccessToken } from '@/shared/api';
import '@/shared/i18n';
import { AppProviders } from '@/app/providers';
import { createAppQueryClient } from '@/app/queryClient';
import { AdminReportsPage } from '../pages/AdminReportsPage';

afterEach(() => {
  clearAccessToken();
  server.resetHandlers();
});

describe('AdminReportsPage real backend AI moderation DTO rendering', () => {
  it('renders backend AI report fields (source=AI, aiScore, reasonCode, targetSnapshot) and normalizes ACCEPTED/REJECTED statuses', async () => {
    setAccessToken('admin-jwt-test-token');
    const capturedAuthHeaders: Array<string | null> = [];
    const capturedStatuses: Array<string | null> = [];

    const backendReports = [
      {
        id: '01960000-0000-7000-8000-900000000001',
        source: 'AI',
        reporter: null,
        targetType: 'COMMENT',
        targetId: '01960000-0000-7000-8000-800000000001',
        targetCourseId: '01960000-0000-7000-8000-700000000001',
        targetOwner: {
          id: '01960000-0000-7000-8000-600000000001',
          email: 'learner@brainmemo.edu.vn',
          displayName: 'Nguyễn Văn Học',
          avatarUrl: null,
        },
        reasonCode: 'AI_HATE_SPEECH',
        description: '[PhoBERT phobert-v2-mod-0.3.1-dual-sarcasm] advisory=REPORT_ADMIN',
        targetSnapshot: 'may bi ngu a, noi chuyen vo duyen vkl',
        status: 'PENDING',
        resolutionReason: null,
        resolvedAt: null,
        createdAt: '2026-11-19T10:00:00Z',
        evidence: [],
        aiScore: 0.73,
      },
      {
        id: '01960000-0000-7000-8000-900000000002',
        source: 'AI',
        reporter: null,
        targetType: 'COMMENT',
        targetId: '01960000-0000-7000-8000-800000000002',
        targetCourseId: '01960000-0000-7000-8000-700000000001',
        targetOwner: {
          id: '01960000-0000-7000-8000-600000000002',
          email: 'user2@brainmemo.edu.vn',
          displayName: 'Trần Thị Bình',
          avatarUrl: null,
        },
        reasonCode: 'AI_HIGH_RISK_HATE',
        description: '[PhoBERT] advisory=AUTO_HIDE_NO_ADMIN',
        targetSnapshot: 'Bình luận xúc phạm nặng đã bị Admin chấp nhận xử lý',
        status: 'ACCEPTED',
        resolutionReason: 'Xác nhận vi phạm',
        resolvedAt: '2026-11-19T10:15:00Z',
        createdAt: '2026-11-19T10:05:00Z',
        evidence: [],
        aiScore: 1.0,
      },
      {
        id: '01960000-0000-7000-8000-900000000003',
        source: 'AI',
        reporter: null,
        targetType: 'COMMENT',
        targetId: '01960000-0000-7000-8000-800000000003',
        targetCourseId: '01960000-0000-7000-8000-700000000001',
        targetOwner: {
          id: '01960000-0000-7000-8000-600000000003',
          email: 'user3@brainmemo.edu.vn',
          displayName: 'Lê Minh Khôi',
          avatarUrl: null,
        },
        reasonCode: 'AI_TOXIC_ATTITUDE',
        description: '[PhoBERT] advisory=REPORT_ADMIN',
        targetSnapshot: 'dễ thế mà cũng kêu',
        status: 'REJECTED',
        resolutionReason: 'Giữ lại theo ngữ cảnh',
        resolvedAt: '2026-11-19T10:20:00Z',
        createdAt: '2026-11-19T10:10:00Z',
        evidence: [],
        aiScore: 0.08,
      },
    ];

    server.use(
      http.get('*/admin/reports', ({ request }) => {
        const url = new URL(request.url);
        const status = url.searchParams.get('status');
        capturedAuthHeaders.push(request.headers.get('authorization'));
        capturedStatuses.push(status);

        const filtered = status
          ? backendReports.filter((item) => item.status === status)
          : backendReports;

        return HttpResponse.json({
          items: filtered,
          meta: { page: 1, pageSize: 25, total: filtered.length, totalPages: 1 },
        });
      }),
    );

    const queryClient = createAppQueryClient({ disableRetry: true });
    render(
      <AppProviders queryClient={queryClient}>
        <MemoryRouter>
          <AdminReportsPage />
        </MemoryRouter>
      </AppProviders>,
    );

    // 1. Default PENDING tab shows AI badge with formatted score, reasonCode, and targetSnapshot
    await waitFor(() => {
      expect(screen.getByText('may bi ngu a, noi chuyen vo duyen vkl')).toBeInTheDocument();
    });
    expect(screen.getByText('AI • 0,73')).toBeInTheDocument();
    expect(screen.getByText('AI_HATE_SPEECH')).toBeInTheDocument();
    expect(screen.getByText('Nguyễn Văn Học')).toBeInTheDocument();
    expect(capturedAuthHeaders[0]).toBe('Bearer admin-jwt-test-token');
    expect(capturedStatuses[0]).toBe('PENDING');

    // 2. Switching to "Đã chấp nhận" queries backend with status=ACCEPTED and displays row
    fireEvent.click(screen.getByRole('button', { name: /Đã chấp nhận/i }));
    await waitFor(() => {
      expect(screen.getByText('Bình luận xúc phạm nặng đã bị Admin chấp nhận xử lý')).toBeInTheDocument();
    });
    expect(screen.getByText('AI • 1,00')).toBeInTheDocument();
    expect(screen.getByText('AI_HIGH_RISK_HATE')).toBeInTheDocument();
    expect(capturedStatuses).toContain('ACCEPTED');

    // 3. Switching to "Đã từ chối" queries backend with status=REJECTED and displays row
    fireEvent.click(screen.getByRole('button', { name: /Đã từ chối/i }));
    await waitFor(() => {
      expect(screen.getByText('dễ thế mà cũng kêu')).toBeInTheDocument();
    });
    expect(screen.getByText('AI • 0,08')).toBeInTheDocument();
    expect(screen.getByText('AI_TOXIC_ATTITUDE')).toBeInTheDocument();
    expect(capturedStatuses).toContain('REJECTED');
  });
});
