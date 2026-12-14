import {ChangeDetectionStrategy, Component, computed, DestroyRef, inject, Input, OnInit, signal} from '@angular/core';
import {takeUntilDestroyed} from '@angular/core/rxjs-interop';
import {FormControl, ReactiveFormsModule} from '@angular/forms';
import {NgbActiveModal} from '@ng-bootstrap/ng-bootstrap';
import {translate, TranslocoDirective} from '@jsverse/transloco';
import {ToastrService} from '@openng/ngx-toastr';
import {concatMap, finalize, from, lastValueFrom, tap} from 'rxjs';
import {OrganizerService} from '../../_services/organizer.service';
import {BookRefresh} from '../../_models/organizer/import';

interface RefreshRow {
  fileId: number;
  name: string;
  hasRecord: boolean;
  result: BookRefresh | null;
  saved?: {ok: boolean, text: string};
}

/**
 * Kavita-mod: asks each book's provider again, by the id its record keeps, and shows what would change. Fill gaps
 * keeps what each book has; Replace takes everything the provider has. Lists gain new values either way. Save writes
 * the books that changed, each on its own, then rescans once.
 */
@Component({
  selector: 'app-refresh-modal',
  templateUrl: './refresh-modal.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, TranslocoDirective]
})
export class RefreshModalComponent implements OnInit {
  protected readonly modal = inject(NgbActiveModal);
  private readonly organizerService = inject(OrganizerService);
  private readonly toastr = inject(ToastrService);
  private readonly destroyRef = inject(DestroyRef);

  /** Every book of this series */
  @Input() seriesId: number | null = null;
  /** Or just these books */
  @Input() fileIds: number[] = [];
  /** With a series: only these of its books; empty means all */
  @Input() onlyFileIds: number[] = [];

  title = signal('');
  rows = signal<RefreshRow[]>([]);
  mode = new FormControl<'fill' | 'replace'>('fill', {nonNullable: true});
  checking = signal(false);
  checked = signal(0);
  saving = signal(false);
  changed = false;

  toSave = computed(() => this.rows().filter(r => r.result?.draft && r.result.changes.length > 0 && !r.saved?.ok));

  ngOnInit() {
    if (this.seriesId !== null) {
      this.organizerService.getLibrarySeries(this.seriesId).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: series => {
          this.title.set(series.seriesName);
          const books = this.onlyFileIds.length > 0 ? series.books.filter(b => this.onlyFileIds.includes(b.draft.fileId!)) : series.books;
          this.rows.set(books.map(b => ({
            fileId: b.draft.fileId!, name: b.draft.relativePath.split('/').pop() ?? b.draft.relativePath,
            hasRecord: b.hasRecord, result: null,
          })));
        },
        error: err => this.toastr.error(typeof err.error === 'string' ? err.error : 'Could not read the series'),
      });
    } else {
      this.rows.set(this.fileIds.map(id => ({fileId: id, name: '#' + id, hasRecord: true, result: null})));
      this.check();
    }
  }

  /** Asks each book's provider, one book at a time, at the providers' polite pace */
  check() {
    this.checking.set(true);
    this.checked.set(0);
    const replace = this.mode.value === 'replace';
    this.rows.update(rows => rows.map(r => ({...r, result: null, saved: undefined})));
    from(this.rows()).pipe(
      concatMap(row => this.organizerService.previewRefresh(row.fileId, replace).pipe(tap(result => {
        this.rows.update(rows => rows.map(r => r.fileId === row.fileId
          ? {...r, result, name: result.relativePath ? (result.relativePath.split('/').pop() ?? r.name) : r.name}
          : r));
        this.checked.update(n => n + 1);
      }))),
      finalize(() => this.checking.set(false)),
      takeUntilDestroyed(this.destroyRef)
    ).subscribe({error: () => this.toastr.error(translate('refresh-modal.check-failed'))});
  }

  fieldLabel(field: string) {
    const key = 'import-edit-modal.field-' + field;
    const label = translate(key);
    return label === key ? field : label;
  }

  async save() {
    const rows = this.toSave();
    if (rows.length === 0) return;

    this.saving.set(true);
    try {
      const results = await lastValueFrom(this.organizerService.saveLibraryBooks(rows.map(r => r.result!.draft!)));
      const byPath = new Map(results.map(r => [r.relativePath, r.result]));
      this.rows.update(all => all.map(row => {
        const result = row.result?.draft ? byPath.get(row.result.draft.relativePath) : undefined;
        if (!result) return row;
        return {...row, saved: {ok: result.success, text: result.success ? translate('refresh-modal.saved-one') : (result.error ?? '')}};
      }));
      const ok = results.filter(r => r.result.success).length;
      if (ok > 0) this.changed = true;
      if (ok === results.length) this.toastr.success(translate('refresh-modal.saved', {count: ok}));
      else this.toastr.warning(translate('refresh-modal.saved-some', {count: ok, left: results.length - ok}));
    } catch {
      this.toastr.error(translate('refresh-modal.save-failed'));
    } finally {
      this.saving.set(false);
    }
  }

  close() {
    this.modal.close(this.changed);
  }
}
