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
  BookMetadata, ImportApplyBatchItem, ImportDraft, ImportItem, LibraryBook, LibrarySeries, MetadataCandidate, MetadataMatch,
  MetadataProvider,
  MetadataSeries
} from '../../_models/organizer/import';
import {Library} from '../../_models/library/library';
import {suggestLibrary} from '../library-suggestion';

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
 * Kavita-mod: match many Import files to one series at once. Opened with a librarySeriesId instead, it matches a
 * series already in a library again: each provider book's details are laid over that file's current details (fields
 * the provider does not give are kept), and Save writes them straight into the files, renaming where needed.
 * Each file is paired with one of the series' books,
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

  @Input() items: ImportItem[] = [];
  @Input() seriesName = '';
  /** A series already in a library, by id, instead of Import files */
  @Input() librarySeriesId: number | null = null;
  /** With a library series: only these of its books (the ones ticked in the series editor); empty means all */
  @Input() onlyFileIds: number[] = [];
  librarySeries = signal<LibrarySeries | null>(null);
  /** Library series: replace each book's details with the match's, or only fill what is empty */
  libraryMode = new FormControl<'replace' | 'fill'>('replace', {nonNullable: true});
  /** Lists keep what they have and gain what is new */
  mergeLists = new FormControl<boolean>(true, {nonNullable: true});
  /** Each library book by the path shown for it */
  private libraryBooks = new Map<string, LibraryBook>();

  get isLibrary() {
    return this.librarySeriesId !== null;
  }

  providers = signal<MetadataProvider[]>([]);
  libraries = signal<Library[]>([]);
  providerControl = new FormControl<string>('ranobedb', {nonNullable: true});
  queryControl = new FormControl<string>('', {nonNullable: true});
  pairByControl = new FormControl<PairBy>('name', {nonNullable: true});

  searching = signal(false);
  searchError = signal<string | null>(null);
  results = signal<MetadataSeries[] | null>(null);
  loadingSeries = signal<string | null>(null);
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
  /** The book list for the dropdowns: volumes out in this language, side books, then volumes not out in it */
  bookGroups = computed(() => [
    {key: 'volumes', books: this.mainBooks().filter(b => b.inLanguage)},
    {key: 'side-books', books: this.books().filter(b => b.isExtra)},
    {key: 'not-in-language', books: this.mainBooks().filter(b => !b.inLanguage)},
  ].filter(g => g.books.length > 0));
  languageName = computed(() => this.chosen() ? this.displayLanguage(this.shared.value.language || 'en') : '');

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
    const {main, paired, last} = this.pairedMain();
    return main.slice(0, last + 1).filter(b => !paired.has(b.providerId)).map(b => b.volume!);
  });
  /** Volumes after the last one paired: out in this language, still to come in it, and not in it at all */
  laterVolumes = computed(() => {
    if (this.chosen() && !this.chosen()!.perVolume) return {out: [], coming: [], notInLanguage: []};
    const {main, last} = this.pairedMain();
    const later = main.slice(last + 1);
    const today = new Date().toISOString().slice(0, 10);
    return {
      out: later.filter(b => b.inLanguage && (!b.releaseDate || b.releaseDate <= today)),
      coming: later.filter(b => b.inLanguage && !!b.releaseDate && b.releaseDate > today),
      notInLanguage: later.filter(b => !b.inLanguage).map(b => b.volume!),
    };
  });

  ngOnInit() {
    if (this.isLibrary) {
      this.organizerService.getLibrarySeries(this.librarySeriesId!).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: series => {
          this.librarySeries.set(series);
          this.seriesName = series.seriesName;
          const books = this.onlyFileIds.length > 0 ? series.books.filter(b => this.onlyFileIds.includes(b.draft.fileId!)) : series.books;
          this.libraryBooks = new Map(books.map(b => [b.draft.relativePath, b]));
          this.items = books.map(b => ({
            relativePath: b.draft.relativePath,
            fileName: b.draft.relativePath.split('/').pop() ?? b.draft.relativePath,
            format: b.format,
            volume: b.draft.metadata.volume ?? b.kavitaVolume,
            nameVolume: b.kavitaVolume,
          }) as unknown as ImportItem);
          this.shared.patchValue({libraryId: series.libraryId});
          this.shared.controls.libraryId.disable();
          this.start();
        },
        error: err => {
          this.toastr.error(typeof err.error === 'string' ? err.error : translate('import-series-modal.search-failed'));
          this.modal.close(false);
        },
      });
    } else {
      this.start();
    }
  }

  private start() {
    this.queryControl.setValue(this.seriesName);
    // Comic archives are most likely manga or manhwa (MangaBaka lists their volumes); EPUBs light novels
    this.providerControl.setValue(this.items.some(i => i.format === 'archive') ? 'mangabaka' : 'ranobedb');
    this.organizerService.getProviders().pipe(takeUntilDestroyed(this.destroyRef)).subscribe(providers => {
      this.providers.set(providers.filter(p => p.supportsSeries));
      if (this.providers().length > 0 && !this.providers().some(p => p.id === this.providerControl.value)) {
        this.providerControl.setValue(this.providers()[0].id);
      }
    });
    this.libraryService.getLibraries().pipe(takeUntilDestroyed(this.destroyRef)).subscribe(libraries => {
      this.libraries.set(libraries);
      if (!this.isLibrary && this.shared.value.libraryId == null) {
        // EPUBs are most likely light novels; what comic archives are is known once a series is chosen
        const epubs = this.items.every(i => i.format === 'epub');
        this.shared.patchValue({libraryId: suggestLibrary(libraries, this.chosen()?.seriesType ?? (epubs ? 'light-novel' : null))});
      }
    });
    this.rows.set(this.sortedItems().map(item => ({item, bookId: null})));
    this.pairByControl.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => this.pair());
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
          this.chosen.set(null);
        },
        error: err => this.searchError.set(typeof err.error === 'string' ? err.error : translate('import-series-modal.search-failed')),
      });
  }

  /** Reads the chosen series with its books, then pairs the files */
  choose(found: MetadataSeries) {
    this.loadingSeries.set(found.providerId);
    this.organizerService.getSeries(found.provider, found.providerId, this.shared.value.language || 'en')
      .pipe(finalize(() => this.loadingSeries.set(null)), takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: series => this.useSeries(series),
        error: err => this.searchError.set(typeof err.error === 'string' ? err.error : translate('import-series-modal.search-failed')),
      });
  }

  /** Back to the search results to choose another series */
  changeSeries() {
    this.chosen.set(null);
    this.rows.set(this.sortedItems().map(item => ({item, bookId: null})));
  }

  private useSeries(found: MetadataSeries) {
    // A provider that knows only the series: one entry per volume number, each getting the series' details
    const series = found.perVolume ? found : {...found, books: this.volumeOnlyBooks(found)};
    this.chosen.set(series);
    this.details.set(new Map());
    this.failedDetails.set(new Set());
    this.shared.patchValue({
      series: series.title,
      // The sources give names given-name-first already; the swap button turns them round if wanted
      // The provider gives one comma-joined line; the box shows one name per line, as the editors do
      writers: (series.authors ?? '').split(',').map(a => a.trim()).filter(a => !!a).join('\n'),
      startYear: series.startYear ? String(series.startYear) : '',
    });
    // The library follows what the provider says the series is, until one is chosen by hand
    if (!this.isLibrary && this.shared.controls.libraryId.pristine) {
      const suggested = suggestLibrary(this.libraries(), series.seriesType);
      if (suggested !== null) this.shared.patchValue({libraryId: suggested});
    }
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

  /** A short label: "Vol. 12 · 2020-10-20", with the book's own title only when it says more than its number */
  bookLabel(book: MetadataCandidate) {
    const chosen = this.chosen();
    let title = book.title;
    for (const prefix of [chosen?.title, chosen?.originalTitleLatin]) {
      if (prefix && title.toLowerCase().startsWith(prefix.toLowerCase())) {
        title = title.slice(prefix.length).replace(/^[\s,:\-–]+/, '');
        break;
      }
    }
    if (/^(vol\.?|volume)?\s*[\d.]+$/i.test(title)) title = '';
    const parts = [book.isExtra ? translate('import-series-modal.side-book') : `Vol. ${book.volume}`];
    if (title) parts.push(title);
    if (book.releaseDate) parts.push(book.releaseDate);
    else if (book.year) parts.push(String(book.year));
    return parts.join(' · ');
  }

  private pairedMain() {
    const paired = new Set(this.rows().map(r => r.bookId).filter(id => !!id));
    const main = this.mainBooks();
    const last = Math.max(-1, ...main.map((b, i) => paired.has(b.providerId) ? i : -1));
    return {main, paired, last};
  }

  /** "27–36" for a run of numbers, otherwise a list */
  volumeList(volumes: string[]) {
    const numbers = volumes.map(Number);
    const isRun = volumes.length > 2 && numbers.every((n, i) => Number.isInteger(n) && (i === 0 || n === numbers[i - 1] + 1));
    return isRun ? `${volumes[0]}–${volumes[volumes.length - 1]}` : volumes.join(', ');
  }

  private displayLanguage(code: string) {
    try {
      return new Intl.DisplayNames(['en'], {type: 'language'}).of(code) ?? code;
    } catch {
      return code;
    }
  }

  /** Swaps a two-part name ("Ainana Hiro" becomes "Hiro Ainana") for every writer */
  swapNameOrder() {
    const writers = this.shared.value.writers ?? '';
    this.shared.patchValue({writers: writers.split('\n').map(w => this.swap(w.trim())).filter(w => !!w).join('\n')});
  }

  /** Reads each paired book's details from the provider, one at a time, at the provider's polite pace */
  private fetchNext() {
    if (this.fetchingId() !== null) return;
    const series = this.chosen();
    if (!series) return;

    if (!series.perVolume) {
      this.fetchSeriesDetails(series);
      return;
    }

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

  /** For a provider that knows only the series: read its details once and give them to every volume */
  private fetchSeriesDetails(series: MetadataSeries) {
    if (series.books.every(b => this.details().has(b.providerId)) || this.failedDetails().has(series.providerId)) return;

    this.fetchingId.set(series.providerId);
    this.organizerService.matchDetails({provider: series.provider, providerId: series.providerId} as MetadataCandidate,
      this.shared.value.language || 'en')
      .pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.fetchingId.set(null)))
      .subscribe({
        next: match => {
          const details = new Map(this.details());
          for (const book of series.books) {
            details.set(book.providerId, {...match, metadata: {...match.metadata, volume: book.volume, title: null}});
          }
          this.details.set(details);
          if (!this.shared.value.publisher && match.metadata.publisher) {
            this.shared.patchValue({publisher: match.metadata.publisher});
          }
        },
        error: () => this.failedDetails.update(f => new Set(f).add(series.providerId)),
      });
  }

  /** Volume entries 1..N for a series-only provider: N is the larger of its volume count and the files' numbers */
  private volumeOnlyBooks(series: MetadataSeries): MetadataCandidate[] {
    const fromFiles = this.items.map(i => Number(i.nameVolume ?? i.volume)).filter(n => Number.isInteger(n) && n > 0);
    const count = Math.max(series.bookCount, ...fromFiles, 0);
    return Array.from({length: count}, (_, i) => ({
      provider: series.provider, providerId: `${series.providerId}#${i + 1}`, title: `Vol. ${i + 1}`,
      series: series.title, volume: String(i + 1), authors: series.authors, year: null, coverUrl: null, note: null,
      releaseId: null, isExtra: false, releaseDate: null, inLanguage: true,
    }));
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

  /** Library series: writes every paired book's details into its file, after asking */
  async saveToLibrary() {
    if (!this.allDetailsReady()) return;
    const rows = this.readyRows();
    const go = await this.confirmService.confirm(translate('import-series-modal.library-confirm',
      {count: rows.length, library: this.librarySeries()?.libraryName ?? ''}));
    if (!go) return;

    this.working.set('applying');
    try {
      const results = await lastValueFrom(this.organizerService.saveLibraryBooks(this.buildDrafts()));
      this.record(results);
      const saved = results.filter(r => r.result.success).length;
      const failed = results.length - saved;
      if (failed === 0) this.toastr.success(translate('import-series-modal.library-saved', {count: saved}));
      else this.toastr.warning(translate('import-series-modal.library-saved-some', {count: saved, left: failed}));
      for (const warning of new Set(results.flatMap(r => r.result.warnings ?? []))) this.toastr.warning(warning);
    } catch {
      this.toastr.error(translate('import-series-modal.apply-failed'));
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
    const drafts = this.buildDrafts();
    await lastValueFrom(from(drafts).pipe(concatMap(d => this.organizerService.saveDraft(d)), toArray()));
    this.changed = true;
  }

  /** Each ready file's draft from its paired book and the shared fields; a library book keeps what the book lacks */
  private buildDrafts(): ImportDraft[] {
    const shared = this.shared.getRawValue();
    // One name per line: a name may hold a comma
    const writers = shared.writers.split('\n').map(w => w.trim()).filter(w => !!w);
    const provider = this.chosen()!.provider;
    const drafts: ImportDraft[] = this.readyRows().map(row => {
      const match = this.details().get(row.bookId!)!;
      // Every field the provider gave is from it; a shared field changed here is a hand edit
      const sources: Record<string, string> = {};
      for (const [field, value] of Object.entries(match.metadata)) {
        if (value !== null && value !== undefined) sources[field] = provider;
      }
      const same = (a: string | null | undefined, b: string | null | undefined) => (a ?? '') === (b ?? '');
      if (shared.series && !same(shared.series, match.metadata.series)) sources['series'] = 'manual';
      if (writers.length > 0 && !same(writers.join(', '), (match.metadata.writers ?? []).join(', '))) sources['writers'] = 'manual';
      if (shared.publisher && !same(shared.publisher, match.metadata.publisher)) sources['publisher'] = 'manual';
      if (shared.language && !same(shared.language, match.metadata.language)) sources['language'] = 'manual';
      return {
        relativePath: row.item.relativePath,
        sources,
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
        // A series-only provider's id is the series'; a per-volume provider's is the book's
        providerIds: {[provider]: this.chosen()!.perVolume ? row.bookId! : this.chosen()!.providerId},
        saved: true,
      };
    });

    return drafts.map(draft => {
      const book = this.libraryBooks.get(draft.relativePath);
      if (!book) return draft;

      const current = book.draft;
      const fill = this.libraryMode.value === 'fill';
      const now = current.metadata as unknown as Record<string, unknown>;
      const empty = (v: unknown) => v === null || v === undefined || v === '' || (Array.isArray(v) && v.length === 0);
      const key = (v: string) => v.toLowerCase().normalize('NFKD').replace(/[^\p{L}\p{N}]+/gu, '');
      const metadata: Record<string, unknown> = {...now};
      for (const [field, value] of Object.entries(draft.metadata)) {
        if (empty(value)) continue;
        const have = now[field];
        if (Array.isArray(value) && Array.isArray(have) && this.mergeLists.value) {
          // Lists keep what they have and gain the new values ("Time-Travel" and "time travel" are one)
          const seen = new Set((have as string[]).map(key));
          metadata[field] = [...have, ...(value as string[]).filter(v => !seen.has(key(v)) && seen.add(key(v)))];
        } else if (field === 'identifiers') {
          metadata[field] = fill ? {...(value as object), ...(have as object ?? {})} : {...(have as object ?? {}), ...(value as object)};
        } else if (!fill || empty(have)) {
          metadata[field] = value;
        }
      }
      return {
        ...draft,
        fileId: current.fileId,
        metadata: metadata as unknown as BookMetadata,
        sources: {...(current.sources ?? {}), ...draft.sources},
        providerIds: {...(current.providerIds ?? {}), ...draft.providerIds},
        libraryId: book.libraryId,
        kind: current.kind,
        startYear: draft.startYear || current.startYear,
        edition: current.edition,
      };
    });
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

  private swap(name: string) {
    const parts = name.split(/\s+/).filter(p => !!p);
    return parts.length === 2 ? `${parts[1]} ${parts[0]}` : name;
  }
}
