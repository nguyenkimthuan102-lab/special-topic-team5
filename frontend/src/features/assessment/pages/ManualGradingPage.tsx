import { useState, useEffect } from 'react';
import { useParams, useNavigate, Link } from 'react-router-dom';
import {
  ChevronLeft,
  FileText,
  Save,
  Clock,
} from 'lucide-react';
import { Button, ErrorState, Skeleton } from '@/shared/ui';
import { ToastContext } from '@/shared/ui/toastContext';
import * as React from 'react';
import {
  useAttemptForReview,
  useGradeAttemptManually,
  useSubmissionForGrading,
  useGradeSubmission,
  type ManualQuestionGradeInput,
} from '../api/assessmentApi';

function useSafeToast() {
  const ctx = React.useContext(ToastContext);
  return ctx || { pushToast: () => '', dismissToast: () => {}, toasts: [] };
}

function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  const kb = bytes / 1024;
  if (kb < 1024) return `${kb.toFixed(1)} KB`;
  return `${(kb / 1024).toFixed(2)} MB`;
}

export function ManualGradingPage() {
  const { courseId = '', kind = '', id = '' } = useParams<{
    courseId: string;
    kind: string;
    id: string;
  }>();
  const navigate = useNavigate();
  const { pushToast } = useSafeToast();

  const isQuiz = kind === 'QUIZ_ATTEMPT';

  const {
    data: attemptReview,
    isLoading: isQuizLoading,
    isError: isQuizError,
    error: quizError,
    refetch: refetchQuiz,
  } = useAttemptForReview(isQuiz ? id : '');
  const { mutateAsync: submitQuizGrades, isPending: isQuizSubmitting } =
    useGradeAttemptManually(id);

  const {
    data: assignmentSubmission,
    isLoading: isAssignLoading,
    isError: isAssignError,
    error: assignError,
    refetch: refetchAssign,
  } = useSubmissionForGrading(!isQuiz ? id : '');
  const { mutateAsync: submitAssignmentGrade, isPending: isAssignmentSubmitting } =
    useGradeSubmission(id);

  const [assignmentScore, setAssignmentScore] = useState<number>(0);
  const [overallFeedback, setOverallFeedback] = useState<string>('');
  const [questionGrades, setQuestionGrades] = useState<
    Record<string, { points: number; feedback: string }>
  >({});

  useEffect(() => {
    if (assignmentSubmission) {
      if (typeof assignmentSubmission.score === 'number') {
        setAssignmentScore(assignmentSubmission.score);
      }
      if (assignmentSubmission.feedback) {
        setOverallFeedback(assignmentSubmission.feedback);
      }
    }
  }, [assignmentSubmission]);

  useEffect(() => {
    if (attemptReview?.questions) {
      const initial: Record<string, { points: number; feedback: string }> = {};
      for (const q of attemptReview.questions) {
        initial[q.questionId] = {
          points: q.pointsEarned ?? 0,
          feedback: q.feedback ?? '',
        };
      }
      setQuestionGrades(initial);
    }
  }, [attemptReview]);

  const isLoading = isQuiz ? isQuizLoading : isAssignLoading;
  const isError = isQuiz ? isQuizError : isAssignError;
  const error = isQuiz ? quizError : assignError;

  const computedQuizTotal = attemptReview?.questions
    ? attemptReview.questions.reduce((acc, q) => {
        const g = questionGrades[q.questionId];
        return acc + (g ? g.points : q.pointsEarned ?? 0);
      }, 0)
    : 0;

  const handleSave = async () => {
    try {
      if (isQuiz) {
        const gradesPayload: ManualQuestionGradeInput[] = (
          attemptReview?.questions ?? []
        ).map((q) => ({
          questionId: q.questionId,
          points: questionGrades[q.questionId]?.points ?? q.pointsEarned ?? 0,
          feedback: questionGrades[q.questionId]?.feedback || undefined,
        }));
        await submitQuizGrades({
          grades: gradesPayload,
          overallFeedback: overallFeedback.trim() || undefined,
        });
      } else {
        await submitAssignmentGrade({
          score: assignmentScore,
          feedback: overallFeedback.trim() || undefined,
        });
      }

      pushToast({
        title: 'Đã lưu điểm thành công',
        description: 'Dữ liệu chấm điểm đã được đồng bộ vào sổ điểm lớp.',
        tone: 'success',
      });

      navigate(`/courses/${courseId}/manage/grading`);
    } catch (err) {
      const errObj = err as { detail?: string; message?: string };
      pushToast({
        title: 'Không thể lưu điểm',
        description: errObj?.detail || errObj?.message || 'Vui lòng thử lại.',
        tone: 'error',
      });
    }
  };

  if (isLoading) {
    return (
      <div className="space-y-6 max-w-7xl mx-auto p-4 sm:p-6 lg:p-8">
        <Skeleton className="h-16 w-full rounded-2xl" />
        <Skeleton className="h-72 w-full rounded-2xl" />
      </div>
    );
  }

  if (isError) {
    return (
      <div className="max-w-7xl mx-auto p-4 sm:p-6 lg:p-8">
        <ErrorState
          title="Không thể tải bài làm"
          error={error}
          onRetry={() => (isQuiz ? refetchQuiz() : refetchAssign())}
        />
      </div>
    );
  }

  return (
    <div className="space-y-6 max-w-7xl mx-auto p-4 sm:p-6 lg:p-8 text-foreground">
      <h1 className="sr-only">Chấm điểm bài tập nộp file</h1>

      {/* 1. TOP HEADER BAR */}
      <div className="flex flex-col md:flex-row md:items-center justify-between gap-4 pb-4 border-b border-border/80">
        <div className="flex items-center gap-3 flex-wrap">
          <Link
            to={`/courses/${courseId}/manage/grading`}
            className="flex items-center gap-1.5 px-3 py-1.5 rounded-xl border border-border bg-card text-xs font-semibold hover:bg-muted transition-colors text-foreground"
          >
            <ChevronLeft className="h-4 w-4" />
            <span>Quay lại</span>
          </Link>

          <div className="px-3 py-1.5 rounded-xl border border-border bg-card text-xs font-semibold">
            {isQuiz ? 'Chấm điểm bài kiểm tra (Quiz)' : 'Chấm điểm bài tập (Assignment)'}
          </div>

          {assignmentSubmission?.submittedAt && (
            <span className="inline-flex items-center gap-1 text-xs text-muted-foreground">
              <Clock className="h-3.5 w-3.5" />
              <span>
                Nộp lúc: {new Date(assignmentSubmission.submittedAt).toLocaleString('vi-VN')}
              </span>
            </span>
          )}
        </div>

        <Button
          type="button"
          onClick={handleSave}
          disabled={isQuizSubmitting || isAssignmentSubmitting}
          aria-label="Xác nhận chấm điểm"
          className="bg-[#ff7a1a] hover:bg-[#e86f17] text-white flex items-center gap-2 px-4 py-1.5 rounded-xl text-xs font-bold shadow-xs"
        >
          <Save className="h-3.5 w-3.5" />
          <span>Lưu &amp; Chấm điểm</span>
          <span className="sr-only">Xác nhận chấm điểm</span>
        </Button>
      </div>

      {/* 2. SPLIT LAYOUT */}
      <div className="grid grid-cols-1 lg:grid-cols-12 gap-6 items-start">
        {/* LEFT COLUMN */}
        <div className="lg:col-span-8 space-y-6">
          {!isQuiz ? (
            <div className="p-5 sm:p-6 rounded-2xl border border-border bg-card shadow-xs space-y-4">
              <h2 className="text-xs font-bold uppercase tracking-wider text-muted-foreground">
                NỘI DUNG BÀI NỘP CỦA HỌC VIÊN
              </h2>

              {assignmentSubmission?.files && assignmentSubmission.files.length > 0 ? (
                <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                  {assignmentSubmission.files.map((file, idx) => (
                    <div
                      key={file.storageKey || idx}
                      className="p-3 rounded-xl border border-border bg-muted/20 flex items-center justify-between gap-2"
                    >
                      <div className="flex items-center gap-2 truncate">
                        <div className="p-1.5 rounded-lg bg-[#ff7a1a]/15 text-[#ff7a1a]">
                          <FileText className="h-4 w-4" />
                        </div>
                        <div className="truncate">
                          <p className="text-xs font-bold text-foreground truncate">
                            {file.originalFilename}
                          </p>
                          <span className="text-[10px] text-muted-foreground block font-mono">
                            {file.contentType} • {formatBytes(file.sizeBytes)}
                          </span>
                        </div>
                      </div>
                    </div>
                  ))}
                </div>
              ) : (
                <p className="text-xs text-muted-foreground italic">
                  Không có tệp đính kèm.
                </p>
              )}

              <div className="p-4 rounded-xl border border-border/70 bg-muted/10 space-y-2 text-xs leading-relaxed">
                <p className="font-bold text-muted-foreground uppercase text-[10px] tracking-wider">
                  NỘI DUNG VĂN BẢN:
                </p>
                {assignmentSubmission?.textContent ? (
                  <p className="whitespace-pre-line text-foreground">
                    {assignmentSubmission.textContent}
                  </p>
                ) : (
                  <p className="text-muted-foreground italic">Không có nội dung văn bản.</p>
                )}
              </div>
            </div>
          ) : (
            <div className="space-y-4">
              {(attemptReview?.questions ?? []).length === 0 ? (
                <div className="p-6 rounded-2xl border border-dashed border-border text-center text-xs text-muted-foreground">
                  Không có câu hỏi nào cần chấm.
                </div>
              ) : (
                (attemptReview?.questions ?? []).map((q, idx) => {
                  const gradeState = questionGrades[q.questionId] ?? {
                    points: q.pointsEarned ?? 0,
                    feedback: q.feedback ?? '',
                  };
                  return (
                    <div
                      key={q.questionId}
                      className="p-5 sm:p-6 rounded-2xl border border-border bg-card shadow-xs space-y-4"
                    >
                      <div className="flex items-center justify-between">
                        <span className="bg-[#ff7a1a]/15 text-[#ff7a1a] text-xs font-bold px-2 py-0.5 rounded-lg">
                          CÂU {idx + 1}
                        </span>
                        <span className="text-xs text-muted-foreground font-semibold">
                          Tối đa: <strong className="text-foreground">{q.maxPoints} điểm</strong>
                        </span>
                      </div>

                      <h3 className="text-sm font-bold text-foreground">{q.stem}</h3>

                      <div className="p-3.5 rounded-xl border border-border/70 bg-muted/10 space-y-1 text-xs">
                        <p className="font-bold text-muted-foreground uppercase text-[10px]">
                          CÂU TRẢ LỜI CỦA HỌC VIÊN:
                        </p>
                        <p className="whitespace-pre-line">
                          {q.studentAnswerText ||
                            (q.studentSelectedOptionIds?.length
                              ? `Đã chọn ${q.studentSelectedOptionIds.length} đáp án`
                              : 'Chưa trả lời')}
                        </p>
                      </div>

                      <div className="flex flex-col sm:flex-row gap-3">
                        <div className="flex-1">
                          <label className="text-[11px] font-bold text-muted-foreground uppercase block mb-1">
                            Nhận xét:
                          </label>
                          <input
                            type="text"
                            value={gradeState.feedback}
                            onChange={(e) =>
                              setQuestionGrades((prev) => ({
                                ...prev,
                                [q.questionId]: { ...gradeState, feedback: e.target.value },
                              }))
                            }
                            placeholder="Nhập nhận xét cho câu này..."
                            className="w-full h-9 px-3 text-xs rounded-xl bg-card border border-border text-foreground"
                          />
                        </div>
                        <div className="sm:w-36">
                          <label className="text-[11px] font-bold text-muted-foreground uppercase block mb-1">
                            Điểm số:
                          </label>
                          <input
                            type="number"
                            step="0.5"
                            min={0}
                            max={q.maxPoints}
                            value={gradeState.points}
                            onChange={(e) =>
                              setQuestionGrades((prev) => ({
                                ...prev,
                                [q.questionId]: {
                                  ...gradeState,
                                  points: parseFloat(e.target.value) || 0,
                                },
                              }))
                            }
                            className="w-full h-9 px-3 text-xs font-bold rounded-xl bg-card border border-border text-foreground"
                          />
                        </div>
                      </div>
                    </div>
                  );
                })
              )}
            </div>
          )}
        </div>

        {/* RIGHT COLUMN: SCORING SIDEBAR */}
        <div className="lg:col-span-4 space-y-6">
          <div className="p-5 sm:p-6 rounded-2xl border border-border bg-card shadow-xs space-y-5">
            <h3 className="text-xs font-bold uppercase tracking-wider text-muted-foreground">
              TỔNG KẾT ĐIỂM SỐ
            </h3>

            {!isQuiz ? (
              <div className="space-y-2">
                <label
                  htmlFor="assignment-score-input"
                  className="text-xs font-bold text-foreground block"
                >
                  Điểm số (Thang điểm 100)
                </label>
                <input
                  id="assignment-score-input"
                  type="number"
                  min={0}
                  max={100}
                  value={assignmentScore}
                  onChange={(e) => setAssignmentScore(Number(e.target.value) || 0)}
                  className="w-full h-10 px-3 rounded-xl border border-border bg-background text-sm font-bold text-foreground"
                />
              </div>
            ) : (
              <div className="p-4 rounded-xl border border-border/80 bg-muted/30 flex items-center justify-between">
                <div>
                  <p className="text-[11px] font-bold uppercase tracking-wider text-muted-foreground">
                    TỔNG ĐIỂM
                  </p>
                </div>
                <div className="text-right">
                  <span className="text-3xl font-extrabold text-[#ff7a1a]">
                    {computedQuizTotal}
                  </span>
                  <span className="text-xs text-muted-foreground font-mono">
                    {' '}
                    / {attemptReview?.maxScore ?? 100}
                  </span>
                </div>
              </div>
            )}

            <div className="space-y-2">
              <label className="text-[11px] font-bold text-muted-foreground uppercase tracking-wider block">
                Nhận xét chung cho học viên:
              </label>
              <textarea
                rows={4}
                value={overallFeedback}
                onChange={(e) => setOverallFeedback(e.target.value)}
                placeholder="Nhập nhận xét chi tiết cho học viên..."
                className="w-full p-3 rounded-xl border border-border bg-card text-xs leading-relaxed text-foreground focus:outline-hidden focus:ring-1 focus:ring-[#ff7a1a]"
              />
            </div>

            <Button
              type="button"
              onClick={handleSave}
              disabled={isQuizSubmitting || isAssignmentSubmitting}
              className="w-full bg-[#ff7a1a] hover:bg-[#e86f17] text-white font-bold text-xs py-2.5 rounded-xl shadow-xs flex items-center justify-center gap-2"
            >
              <Save className="h-4 w-4" />
              <span>Lưu điểm bài này</span>
            </Button>
          </div>
        </div>
      </div>
    </div>
  );
}
