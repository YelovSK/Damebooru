import { ChangeDetectionStrategy, Component, DestroyRef, type ElementRef, computed, effect, inject, input, linkedSignal, signal, viewChild } from '@angular/core';
import { CommonModule } from '@angular/common';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { catchError, EMPTY, exhaustMap, forkJoin, interval, startWith, Subject, switchMap, timer } from 'rxjs';
import { FormsModule } from '@angular/forms';
import cronstrue from 'cronstrue';

import { DamebooruService } from '../../services/api/damebooru/damebooru.service';
import { type CronPreview, type JobExecution, type JobMode, type JobProgress, JobStatus, type JobViewModel, type ScheduledJob } from '../../services/api/damebooru/models';
import { ButtonDirective, InputDirective } from '@shared/directives';
import { FormCheckboxComponent } from '../../shared/components/form-checkbox/form-checkbox.component';
import { CollapsibleComponent } from '../../shared/components/collapsible/collapsible.component';
import { PaginatorComponent } from '../../shared/components/paginator/paginator.component';
import { ProgressBarComponent } from '../../shared/components/progress-bar/progress-bar.component';
import { type DataTableColumn, DataTableComponent } from '../../shared/components/data-table/data-table.component';
import { TooltipDirective } from '../../shared/directives';
import { formatDateTime } from '../../shared/pipes/date-time.pipe';
import { RelativeDurationPipe } from '../../shared/pipes/relative-duration.pipe';
import { ToastService } from '../../services/toast.service';
import { ConfirmService } from '../../services/confirm.service';
import { PageComponent } from '@shared/components/page/page.component';
import { JOB_HISTORY_PAGE_SIZE, type JobsPageData } from './jobs.resolver';
import { errorMessage } from '@shared/utils/http-error';

const LIVE_JOBS_POLL_MS = 2000;
const CLOCK_TICK_MS = 1000;
const CRON_PREVIEW_DEBOUNCE_MS = 350;
const UPCOMING_RUN_COUNT = 3;

const JOB_STATUS_LABELS: Record<JobStatus, string> = {
  [JobStatus.Idle]: 'Idle',
  [JobStatus.Running]: 'Running',
  [JobStatus.Completed]: 'Completed',
  [JobStatus.Failed]: 'Failed',
  [JobStatus.Cancelled]: 'Cancelled'
};

const JOB_STATUS_CLASSES: Partial<Record<JobStatus, string>> = {
  [JobStatus.Running]: 'text-accent',
  [JobStatus.Failed]: 'text-danger',
  [JobStatus.Cancelled]: 'text-warning',
};

function describeCron(expression: string): string {
  try {
    return cronstrue.toString(expression, { use24HourTimeFormat: true });
  } catch {
    return expression;
  }
}

interface CronDraft {
  scheduleId: number;
  text: string;
  preview?: CronPreview;
}

interface JobRow {
  job: JobViewModel;
  schedule?: ScheduledJob;
}

@Component({
  selector: 'app-jobs-page',
  standalone: true,
  imports: [PageComponent, CommonModule, FormsModule, ButtonDirective, InputDirective, FormCheckboxComponent, CollapsibleComponent, PaginatorComponent, ProgressBarComponent, DataTableComponent, TooltipDirective, RelativeDurationPipe],
  templateUrl: './jobs.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class JobsPageComponent {
  private readonly damebooru = inject(DamebooruService);
  private readonly toast = inject(ToastService);
  private readonly confirmService = inject(ConfirmService);
  private readonly destroyRef = inject(DestroyRef);

  readonly data = input.required<JobsPageData>();

  readonly jobs = linkedSignal(() => this.data().jobs);
  readonly schedules = linkedSignal(() => this.data().schedules);
  readonly history = linkedSignal(() => this.data().history.items);
  readonly historyTotal = linkedSignal(() => this.data().history.total);
  readonly historyPage = signal(1);
  readonly historyTotalPages = computed(() => Math.max(1, Math.ceil(this.historyTotal() / JOB_HISTORY_PAGE_SIZE)));

  private readonly rows = computed<JobRow[]>(() => {
    const schedulesByKey = new Map(this.schedules().map(schedule => [schedule.jobKey, schedule]));
    return this.jobs().map(job => ({ job, schedule: schedulesByKey.get(job.key) }));
  });

  readonly routineRows = computed(() => this.rows().filter(row => row.job.schedulable));
  readonly rebuildRows = computed(() => this.rows().filter(row => !row.job.schedulable));

  readonly scheduleDescriptions = computed(() => new Map(this.schedules().map(schedule => [schedule.id, describeCron(schedule.cronExpression)])));

  /** The schedule whose cron expression is open for editing; only one at a time. */
  readonly cronDraft = signal<CronDraft | null>(null);
  private readonly cronEditor = viewChild<ElementRef<HTMLInputElement>>('cronEditor');
  readonly now = signal(Date.now());

  readonly historyColumns: DataTableColumn<JobExecution>[] = [
    {
      key: 'jobName',
      label: 'Job',
      value: run => run.jobName,
      cellClass: () => 'text-fg whitespace-nowrap',
    },
    {
      key: 'status',
      label: 'Status',
      value: run => this.getStatusText(run.status),
      cellClass: run => JOB_STATUS_CLASSES[run.status] ?? 'text-fg-muted',
    },
    {
      key: 'startTime',
      label: 'Started',
      value: run => formatDateTime(run.startTime),
      cellClass: () => 'text-fg-muted whitespace-nowrap',
    },
    {
      key: 'duration',
      label: 'Duration',
      value: run => this.getHistoryDuration(run),
      cellClass: () => 'text-fg-muted whitespace-nowrap',
    },
    {
      key: 'result',
      label: 'Result',
      value: run => run.progress ? this.formatActivity(run.progress) : run.result || '-',
      cellClass: run => run.status === JobStatus.Failed ? 'text-danger' : 'text-fg',
    },
  ];

  readonly cronExamples = [
    'Every 6 hours: 0 */6 * * *',
    'Every day at 03:00: 0 3 * * *',
    'Every Sunday at 03:00: 0 3 * * 0',
    'Every 15 minutes: */15 * * * *'
  ];

  private readonly refresh$ = new Subject<void>();
  private cronPreviewTimer?: ReturnType<typeof setTimeout>;

  constructor() {
    this.destroyRef.onDestroy(() => clearTimeout(this.cronPreviewTimer));
    effect(() => this.cronEditor()?.nativeElement.focus());

    this.refresh$
      .pipe(
        startWith(undefined),
        switchMap(() => timer(0, LIVE_JOBS_POLL_MS).pipe(exhaustMap(() => this.loadJobsAndHistory()))),
        takeUntilDestroyed(),
      )
      .subscribe(({ jobs, history }) => {
        this.jobs.set(jobs);
        this.history.set(history.items);
        this.historyTotal.set(history.total);
      });

    interval(CLOCK_TICK_MS)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.now.set(Date.now()));
  }

  onHistoryPageChange(page: number) {
    this.historyPage.set(page);
    this.refresh$.next();
  }

  runJob(key: string, mode: JobMode) {
    this.damebooru.startJob(key, mode).subscribe({
      next: () => this.refresh$.next(),
      error: (err) => this.toast.error(errorMessage('Failed to start job', err))
    });
  }

  cancelJob(id: number) {
    this.confirmService.confirm({
      title: 'Cancel Job',
      message: 'Are you sure you want to cancel this job?',
      confirmText: 'Cancel Job',
      variant: 'danger'
    }).subscribe(confirmed => {
      if (!confirmed) return;
      this.damebooru.cancelJob(id).subscribe({
        next: () => this.refresh$.next(),
        error: err => this.toast.error(errorMessage('Failed to cancel job', err)),
      });
    });
  }

  editCron(schedule: ScheduledJob): void {
    clearTimeout(this.cronPreviewTimer);
    this.cronDraft.set({ scheduleId: schedule.id, text: schedule.cronExpression });
  }

  onCronInput(value: string): void {
    this.cronDraft.update(draft => draft && { ...draft, text: value });
    this.queueCronPreview(value);
  }

  commitCron(schedule: ScheduledJob): void {
    const draft = this.cronDraft();
    if (draft?.scheduleId !== schedule.id) {
      return;
    }

    const text = draft.text.trim();
    if (text === schedule.cronExpression) {
      this.closeCronEditor();
      return;
    }

    this.saveSchedule(schedule, { cronExpression: text, isEnabled: schedule.isEnabled });
  }

  closeCronEditor(): void {
    clearTimeout(this.cronPreviewTimer);
    this.cronDraft.set(null);
  }

  setEnabled(schedule: ScheduledJob, isEnabled: boolean): void {
    this.saveSchedule(schedule, { cronExpression: schedule.cronExpression, isEnabled });
  }

  formatRuns(runs: string[]): string {
    return runs.map(run => formatDateTime(run)).join('  ·  ');
  }

  getStatusText(status: JobStatus): string {
    return JOB_STATUS_LABELS[status] ?? 'Unknown';
  }

  getProgressPercent({ current, total }: JobProgress): number {
    return current != null && total ? Math.max(0, Math.min(100, (current / total) * 100)) : 0;
  }

  isDeterminateProgress({ current, total }: JobProgress): boolean {
    return current != null && !!total;
  }

  formatActivity(progress: JobProgress): string {
    return this.isDeterminateProgress(progress) ? `${progress.activity} (${progress.current}/${progress.total})` : progress.activity;
  }

  trackHistoryRow = (row: JobExecution): number => row.id;

  private saveSchedule(schedule: ScheduledJob, update: Pick<ScheduledJob, 'cronExpression' | 'isEnabled'>): void {
    this.damebooru.updateJobSchedule(schedule.id, update).subscribe({
      next: saved => {
        this.schedules.update(schedules => schedules.map(s => s.id === saved.id ? saved : s));
        if (this.cronDraft()?.scheduleId === saved.id) {
          this.closeCronEditor();
        }
      },
      error: (err) => this.toast.error(errorMessage('Failed to update schedule', err))
    });
  }

  private getHistoryDuration(run: JobExecution): string {
    const startMs = Date.parse(run.startTime);
    const endMs = run.endTime ? Date.parse(run.endTime) : run.status === JobStatus.Running ? this.now() : NaN;

    if (!Number.isFinite(startMs) || !Number.isFinite(endMs)) {
      return '-';
    }

    const diffMs = Math.max(0, endMs - startMs);
    if (diffMs < 1000) {
      return `${Math.round(diffMs)} ms`;
    }

    if (diffMs < 60_000) {
      return `${(diffMs / 1000).toFixed(1)}s`;
    }

    const totalSeconds = Math.floor(diffMs / 1000);
    return `${Math.floor(totalSeconds / 60)}m ${totalSeconds % 60}s`;
  }

  private loadJobsAndHistory() {
    return forkJoin({
      jobs: this.damebooru.getJobs(),
      history: this.damebooru.getJobHistory(JOB_HISTORY_PAGE_SIZE, this.historyPage()),
    }).pipe(catchError(() => EMPTY));
  }

  private queueCronPreview(expression: string): void {
    const normalized = expression.trim();
    clearTimeout(this.cronPreviewTimer);

    if (!normalized) {
      this.setCronPreview({ isValid: false, error: 'Cron expression is required.', nextRuns: [] });
      return;
    }

    this.cronPreviewTimer = setTimeout(() => {
      this.damebooru.previewCronExpression(normalized, UPCOMING_RUN_COUNT).subscribe({
        next: preview => {
          if (this.cronDraft()?.text.trim() === normalized) {
            this.setCronPreview(preview);
          }
        },
        error: () => {
          if (this.cronDraft()?.text.trim() === normalized) {
            this.setCronPreview({ isValid: false, error: 'Failed to validate cron expression.', nextRuns: [] });
          }
        }
      });
    }, CRON_PREVIEW_DEBOUNCE_MS);
  }

  private setCronPreview(preview: CronPreview): void {
    this.cronDraft.update(draft => draft && { ...draft, preview });
  }
}
