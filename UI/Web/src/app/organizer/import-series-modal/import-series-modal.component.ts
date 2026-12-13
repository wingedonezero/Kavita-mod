import {ChangeDetectionStrategy, Component, computed, DestroyRef, inject, Input, OnInit, signal} from '@angular/core';
import {takeUntilDestroyed} from '@angular/core/rxjs-interop';
import {FormControl, FormGroup, ReactiveFormsModule} from '@angular/forms';
import {NgbActiveModal} from '@ng-bootstrap/ng-bootstrap';
import {translate, TranslocoDirective} from '@jsverse/transloco';
import {ToastrService} from '@openng/ngx-toastr';
import {concatMap, finalize, from, lastValueFrom, toArray} from 'rxjs';
import {OrganizerService} from '../../_services/organizer.service';
import {LibraryService} from '../../_services/library.service';
import {ConfirmService} from '../../shared/confirm.service';
import {
  ImportApplyBatchItem, ImportDraft, ImportItem, MetadataCandidate, MetadataMatch, MetadataProvider, MetadataSeries
} from '../../_models/organizer/import';
import {Library, LibraryType} from '../../_models/library/library';

/** How files are paired with the series' books */
export type PairBy = 'name' | 'order' | 'inside';

interface PairRow {
  item: ImportItem;
  /** The provider's book this file is paired with; '' when left out, null when nothing fits */
  bookId: string | null;
  /** What happened on Apply */
  outcome?: {ok: boolean, text: string};
}

type RowStatus = 'ready' | 'conflict' | 'unpaired' | 'left-out';

/**
 * Kavita-mod: match many Import files to one series at once. Each file is paired with one of the series' books,
 * the pairing can be changed per file, and each book's details become that file's draft. Apply files them one after
 * another, each checked on its own, with one library scan at the end.
 */
@Component({
  selector: 'app-import-series-modal',
  templateUrl: './import-series-modal.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, TranslocoDirective]
})
export class ImportSeriesModalComponent implements OnInit {
  protected readonly modal = inject(NgbActiveModal);
  private readonly organizerService = inject(OrganizerService);
  private readonly libraryService = inject(LibraryService);
  private readonly confirmService = inject(ConfirmService);
  private readonly toastr = inject(ToastrService);
  private readonly destroyRef = inject(DestroyRef);

  @Input({required: true}) items: ImportItem[] = [];
  @Input() seriesName = '';

  providers = signal<MetadataProvider[]>([]);
  libraries = signal<Library[]>([]);
  providerControl = new FormControl<string>('ranobedb', {nonNullable: true});
  queryControl = new FormControl<string>('', {nonNullable: true});
  pairByControl = new FormControl<PairBy>('name', {nonNullable: true});

  searching = signal(false);
  searchError = signal<string | null>(null);
  results = signal<MetadataSeries[] | null>(null);
  chosen = signal<MetadataSeries | null>(null);

  shared = new FormGroup({
    series: new FormControl<string>('', {nonNullable: true}),
    writers: new FormControl<string>('', {nonNullable: true}),
    publisher: new FormControl<string>('', {nonNullable: true}),
    language: new FormControl<string>('en', {nonNullable: true}),
    libraryId: new FormControl<number | null>(null),
    startYear: new FormControl<string>('', {nonNullable: true}),
  });

  rows = signal<PairRow[]>([]);
  details = signal<ReadonlyMap<string, MetadataMatch>>(new Map());
  failedDetails = signal<ReadonlySet<string>>(new Set());
  fetchingId = signal<string | null>(null);
  working = signal<'saving' | 'applying' | null>(null);
  /** True once something was saved or filed, so the Import list reloads */
  changed = false;

  books = computed(() => this.chosen()?.books ?? []);
  mainBooks = computed(() => this.books().filter(b => !b.isExtra && b.volume));

  statuses = computed(() => {
    const counts = new Map<string, number>();
    for (const row of this.rows()) {
      if (row.bookId) counts.set(row.bookId, (counts.get(row.bookId) ?? 0) + 1);
    }
    return this.rows().map<RowStatus>(row => {
      if (row.bookId === '') return 'left-out';
      if (!row.bookId) return 'unpaired';
      return (counts.get(row.bookId) ?? 0) > 1 ? 'conflict' : 'ready';
    });
  });

  readyRows = computed(() => this.rows().filter((_, i) => this.statuses()[i] === 'ready' && !this.rows()[i].outcome?.ok));
  conflictCount = computed(() => this.statuses().filter(s => s === 'conflict').length);
  unpairedCount = computed(() => this.statuses().filter(s => s === 'unpaired').length);
  detailsReady = computed(() => this.readyRows().filter(r => this.details().has(r.bookId!)).length);
  allDetailsReady = computed(() => this.readyRows().length > 0 && this.detailsReady() === this.readyRows().length);

  /** Main volumes up to the highest one paired that have no file */
  missingVolumes = computed(() => {
    const paired = new Set(this.rows().map(r => r.bookId).filter(id => !!id));
    const main = this.mainBooks();
    const last = Math.max(-1, ...main.map((b, i) => paired.has(b.providerId) ? i : -1));
    return main.slice(0, last + 1).filter(b => !paired.has(b.providerId)).map(b => b.volume!);
  });
  laterBooks = computed(() => {
    const paired = new Set(this.rows().map(r => r.bookId).filter(id => !!id));
    const main = this.mainBooks();
    const last = Math.max(-1, ...main.map((b, i) => paired.has(b.providerId) ? i : -1));
    return main.length - last - 1;
  });

  ngOnInit() {
    this.queryControl.setValue(this.seriesName);
    this.organizerService.getProviders().pipe(takeUntilDestroyed(this.destroyRef)).subscribe(providers => {
      this.providers.set(providers.filter(p => p.supportsSeries));
      if (this.providers().length > 0 && !this.providers().some(p => p.id === this.providerControl.value)) {
        this.providerControl.setValue(this.providers()[0].id);
      }
    });
    this.libraryService.getLibraries().pipe(takeUntilDestroyed(this.destroyRef)).subscribe(libraries => {
      this.libraries.set(libraries);
      if (this.shared.value.libraryId == null) {
        this.shared.patchValue({libraryId: libraries.find(l => l.type === LibraryType.LightNovel)?.id ?? null});
      }
    });
    this.rows.set(this.sortedItems().map(item => ({item, bookId: null})));
    this.pairByControl.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => this.pair());

    if (this.seriesName) this.search();
  }

  search() {
    const query = this.queryControl.value.trim();
    if (!query) return;

    this.searching.set(true);
    this.searchError.set(null);
    this.organizerService.searchSeries(this.providerControl.value, query, this.shared.value.language || 'en')
      .pipe(finalize(() => this.searching.set(false)), takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: results => {
          this.results.set(results);
          if (results.length === 1) this.choose(results[0]);
        },
        error: err => this.searchError.set(typeof err.error === 'string' ? err.error : translate('import-series-modal.search-failed')),
      });
  }

  choose(series: MetadataSeries) {
    this.chosen.set(series);
    this.details.set(new Map());
    this.failedDetails.set(new Set());
    this.shared.patchValue({
      series: series.title,
      writers: (series.authors ?? '').split(',').map(a => this.givenNameFirst(a.trim())).filter(a => !!a).join(', '),
      startYear: series.startYear ? String(series.startYear) : '',
    });
    this.pair();
  }

  /** Pairs every file with a book by the chosen rule */
  pair() {
    const main = this.mainBooks();
    const byVolume = new Map(main.map(b => [this.normalVolume(b.volume), b.providerId]));
    const pairBy = this.pairByControl.value;
    const rows = this.sortedItems().map((item, index) => {
      let bookId: string | null = null;
      if (pairBy === 'order') {
        bookId = main[index]?.providerId ?? null;
      } else {
        const volume = pairBy === 'name' ? (item.nameVolume ?? item.volume) : item.volume;
        bookId = volume ? (byVolume.get(this.normalVolume(volume)) ?? null) : null;
      }
      return {item, bookId};
    });
    this.rows.set(rows);
    this.fetchNext();
  }

  setBook(index: number, bookId: string) {
    this.rows.update(rows => rows.map((r, i) => i === index ? {...r, bookId: bookId === 'none' ? null : bookId} : r));
    this.fetchNext();
  }

  book(bookId: string | null): MetadataCandidate | undefined {
    return bookId ? this.books().find(b => b.providerId === bookId) : undefined;
  }

  bookLabel(book: MetadataCandidate) {
    return book.isExtra ? translate('import-series-modal.side-book', {title: book.title})
      : translate('import-series-modal.volume-option', {volume: book.volume, title: book.title});
  }

  /** Swaps a two-part name ("Ainana Hiro" becomes "Hiro Ainana") for every writer */
  swapNameOrder() {
    const writers = this.shared.value.writers ?? '';
    this.shared.patchValue({writers: writers.split(',').map(w => this.swap(w.trim())).filter(w => !!w).join(', ')});
  }

  /** Reads each paired book's details from the provider, one at a time, at the provider's polite pace */
  private fetchNext() {
    if (this.fetchingId() !== null) return;
    const series = this.chosen();
    if (!series) return;

    const next = this.rows().map(r => r.bookId)
      .find(id => !!id && !this.details().has(id) && !this.failedDetails().has(id));
    const book = next ? this.book(next) : undefined;
    if (!book) return;

    this.fetchingId.set(book.providerId);
    this.organizerService.matchDetails(book, this.shared.value.language || 'en')
      .pipe(takeUntilDestroyed(this.destroyRef), finalize(() => {
        this.fetchingId.set(null);
        this.fetchNext();
      }))
      .subscribe({
        next: match => {
          this.details.update(d => new Map(d).set(book.providerId, match));
          if (!this.shared.value.publisher && match.metadata.publisher) {
            this.shared.patchValue({publisher: match.metadata.publisher});
          }
        },
        error: () => this.failedDetails.update(f => new Set(f).add(book.providerId)),
      });
  }

  retryFailed() {
    this.failedDetails.set(new Set());
    this.fetchNext();
  }

  async saveDrafts() {
    if (!this.allDetailsReady()) return;
    this.working.set('saving');
    try {
      await this.saveAll();
      this.toastr.success(translate('import-series-modal.saved', {count: this.readyRows().length}));
      this.modal.close(true);
    } catch {
      this.toastr.error(translate('import-series-modal.save-failed'));
    } finally {
      this.working.set(null);
    }
  }

  async apply() {
    if (!this.allDetailsReady()) return;
    if (this.shared.value.libraryId == null) {
      this.toastr.error(translate('import-series-modal.choose-library'));
      return;
    }

    this.working.set('applying');
    try {
      const rows = this.readyRows();
      await this.saveAll();
      let results = await lastValueFrom(this.organizerService.applyBatch(rows.map(r => r.item.relativePath)));
      this.record(results);

      const waiting = results.filter(r => r.result.needsConfirmation);
      if (waiting.length > 0) {
        const warnings = [...new Set(waiting.flatMap(r => r.result.warnings))];
        const go = await this.confirmService.confirm(translate('import-series-modal.confirm',
          {count: waiting.length, warnings: warnings.join('. ')}));
        if (go) {
          results = await lastValueFrom(this.organizerService.applyBatch(waiting.map(r => r.relativePath), true));
          this.record(results);
        }
      }

      const filed = this.rows().filter(r => r.outcome?.ok).length;
      const left = this.rows().filter(r => r.outcome && !r.outcome.ok).length;
      if (left === 0) {
        this.toastr.success(translate('import-series-modal.applied', {count: filed}));
      } else {
        this.toastr.warning(translate('import-series-modal.applied-some', {count: filed, left}));
      }
    } catch {
      this.toastr.error(translate('import-series-modal.apply-failed'));
    } finally {
      this.working.set(null);
    }
  }

  close() {
    this.modal.close(this.changed);
  }

  private async saveAll() {
    const shared = this.shared.getRawValue();
    const writers = shared.writers.split(',').map(w => w.trim()).filter(w => !!w);
    const provider = this.chosen()!.provider;
    const drafts: ImportDraft[] = this.readyRows().map(row => {
      const match = this.details().get(row.bookId!)!;
      return {
        relativePath: row.item.relativePath,
        metadata: {
          ...match.metadata,
          series: shared.series || match.metadata.series,
          writers: writers.length > 0 ? writers : match.metadata.writers,
          publisher: shared.publisher || match.metadata.publisher,
          language: shared.language || match.metadata.language,
        },
        libraryId: shared.libraryId,
        kind: null,
        startYear: shared.startYear || match.startYear,
        edition: null,
        providerIds: {[provider]: row.bookId!},
        saved: true,
      };
    });

    await lastValueFrom(from(drafts).pipe(concatMap(d => this.organizerService.saveDraft(d)), toArray()));
    this.changed = true;
  }

  private record(results: ImportApplyBatchItem[]) {
    const byPath = new Map(results.map(r => [r.relativePath, r.result]));
    this.rows.update(rows => rows.map(row => {
      const result = byPath.get(row.item.relativePath);
      if (!result) return row;
      const text: string = result.success ? (result.targetPath ?? '')
        : result.needsConfirmation ? translate('import-series-modal.needs-confirming')
        : (result.error ?? translate('import-series-modal.apply-failed'));
      return {...row, outcome: {ok: result.success, text}};
    }));
    if (results.some(r => r.result.success)) this.changed = true;
  }

  /** Files sorted by name the way people read numbers (v2 before v10) */
  private sortedItems() {
    return [...this.items].sort((a, b) => a.fileName.localeCompare(b.fileName, undefined, {numeric: true, sensitivity: 'base'}));
  }

  private normalVolume(volume: string | null | undefined) {
    const n = Number(volume);
    return Number.isFinite(n) ? String(n) : (volume ?? '').trim().toLowerCase();
  }

  /** RanobeDB writes Japanese names family name first; English covers put the given name first */
  private givenNameFirst(name: string) {
    return this.providerControl.value === 'ranobedb' ? this.swap(name) : name;
  }

  private swap(name: string) {
    const parts = name.split(/\s+/).filter(p => !!p);
    return parts.length === 2 ? `${parts[1]} ${parts[0]}` : name;
  }
}
