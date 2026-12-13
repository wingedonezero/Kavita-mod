import {SlicePipe} from '@angular/common';
import {ChangeDetectionStrategy, Component, DestroyRef, inject, Input, OnInit, signal} from '@angular/core';
import {takeUntilDestroyed} from '@angular/core/rxjs-interop';
import {FormControl, FormGroup, ReactiveFormsModule} from '@angular/forms';
import {NgbActiveModal} from '@ng-bootstrap/ng-bootstrap';
import {translate, TranslocoDirective} from '@jsverse/transloco';
import {ToastrService} from '@openng/ngx-toastr';
import {debounceTime, map, switchMap} from 'rxjs';
import {OrganizerService} from '../../_services/organizer.service';
import {LibraryService} from '../../_services/library.service';
import {
  BookKind, BookMetadata, ImportDraft, ImportItem, ImportNamePreview, LibraryBook, MetadataCandidate, MetadataMatch, MetadataProvider
} from '../../_models/organizer/import';
import {Library} from '../../_models/library/library';
import {Tabs} from '../../_models/tabs';
import {EditModalShellComponent} from '../../shared/edit-modal-shell/edit-modal-shell.component';
import {EditTabDirective} from '../../shared/_directive/edit-tab.directive';
import {SettingItemComponent} from '../../settings/_components/setting-item/setting-item.component';
import {FormFieldDirective} from '../../_directives/form-field.directive';
import {BytesPipe} from '../../_pipes/bytes.pipe';

interface CompareRow {
  field: string;
  current: string;
  incoming: string;
  use: boolean;
}

/**
 * Kavita-mod: edit the details of a file waiting in Import, choose its library and see the name it would get.
 * Saves a draft only; nothing is written to the file until Apply.
 * Opened with a fileId instead, it edits a book already in a library: Save writes into the file and its record at
 * once, and renames it if its name changes. The book stays in its library.
 */
@Component({
  selector: 'app-import-edit-modal',
  templateUrl: './import-edit-modal.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, TranslocoDirective, EditModalShellComponent, EditTabDirective, SettingItemComponent,
    FormFieldDirective, BytesPipe, SlicePipe]
})
export class ImportEditModalComponent implements OnInit {
  protected readonly modal = inject(NgbActiveModal);
  private readonly organizerService = inject(OrganizerService);
  private readonly libraryService = inject(LibraryService);
  private readonly toastr = inject(ToastrService);
  private readonly destroyRef = inject(DestroyRef);

  /** A file in Import */
  @Input() item: ImportItem | null = null;
  /** Or a book already in a library, by its file id */
  @Input() fileId: number | null = null;
  libraryBook = signal<LibraryBook | null>(null);
  saving = signal(false);

  get isLibraryBook() {
    return this.fileId !== null;
  }

  get fileLabel() {
    return this.item?.relativePath ?? this.libraryBook()?.draft.relativePath ?? '';
  }

  protected readonly Tabs = Tabs;
  protected readonly kinds = [BookKind.Volume, BookKind.SeriesBook, BookKind.Chapter, BookKind.Issue, BookKind.Single];
  activeId = Tabs.General;
  loading = signal(true);
  libraries = signal<Library[]>([]);
  preview = signal<ImportNamePreview | null>(null);
  providerIds: Record<string, string> = {};
  /** Fields the form has no box for, carried through untouched (e.g. ids, status, original title) */
  extra: Partial<BookMetadata> = {};
  /** Where each field's value came from, and the value it had then, to tell later hand edits apart */
  private sources: Record<string, {source: string, value: string}> = {};

  // Search tab
  providers = signal<MetadataProvider[]>([]);
  providerControl = new FormControl<string>('ranobedb', {nonNullable: true});
  queryControl = new FormControl<string>('', {nonNullable: true});
  isbnControl = new FormControl<string>('', {nonNullable: true});
  searching = signal(false);
  searchError = signal<string | null>(null);
  candidates = signal<MetadataCandidate[] | null>(null);
  match = signal<MetadataMatch | null>(null);
  compareRows = signal<CompareRow[]>([]);

  editForm = new FormGroup({
    title: new FormControl<string>(''),
    series: new FormControl<string>(''),
    volume: new FormControl<string>(''),
    number: new FormControl<string>(''),
    writers: new FormControl<string>(''),
    translators: new FormControl<string>(''),
    publisher: new FormControl<string>(''),
    language: new FormControl<string>(''),
    releaseDate: new FormControl<string>('', {validators: c => !c.value || /^\d{4}(-\d{2}(-\d{2})?)?$/.test(c.value) ? null : {date: true}}),
    summary: new FormControl<string>(''),
    isbn: new FormControl<string>(''),
    genres: new FormControl<string>(''),
    tags: new FormControl<string>(''),
    illustrators: new FormControl<string>(''),
    libraryId: new FormControl<number | null>(null),
    kind: new FormControl<BookKind | null>(null),
    startYear: new FormControl<string>(''),
    edition: new FormControl<string>(''),
  });

  ngOnInit() {
    this.libraryService.getLibraries().pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(libraries => this.libraries.set(libraries));
    this.organizerService.getProviders().pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(providers => this.providers.set(providers));

    const draft$ = this.isLibraryBook
      ? this.organizerService.getLibraryBook(this.fileId!).pipe(map(book => {
          this.libraryBook.set(book);
          return book.draft;
        }))
      : this.organizerService.getDraft(this.item!.relativePath);

    draft$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({error: err => {
      this.toastr.error(typeof err.error === 'string' ? err.error : 'Could not open the book');
      this.modal.close(false);
    }, next: draft => {
      const m = draft.metadata;
      this.editForm.patchValue({
        title: m.title ?? '', series: m.series ?? '', volume: m.volume ?? '', number: m.number ?? '',
        writers: (m.writers ?? []).join(', '), translators: (m.translators ?? []).join(', '),
        publisher: m.publisher ?? '', language: m.language ?? '', releaseDate: m.releaseDate ?? '',
        summary: m.summary ?? '', isbn: m.isbn ?? '', genres: (m.genres ?? []).join(', '),
        tags: (m.tags ?? []).join(', '), illustrators: (m.illustrators ?? []).join(', '),
        libraryId: draft.libraryId, kind: draft.kind, startYear: draft.startYear ?? '', edition: draft.edition ?? '',
      });
      this.providerIds = {...(draft.providerIds ?? {})};
      this.extra = this.extraFields(m);
      const values = this.editForm.getRawValue() as Record<string, unknown>;
      for (const [field, source] of Object.entries(draft.sources ?? {})) {
        this.sources[field] = {source, value: String(values[field] ?? '')};
      }
      this.queryControl.setValue(m.series ?? m.title ?? '');
      this.isbnControl.setValue(m.isbn ?? '');
      if (this.isLibraryBook) this.editForm.controls.libraryId.disable({emitEvent: false});
      this.loading.set(false);
      this.refreshPreview();
    }});

    this.editForm.valueChanges.pipe(
      debounceTime(400),
      switchMap(() => this.organizerService.previewName(this.toDraft())),
      takeUntilDestroyed(this.destroyRef)
    ).subscribe(preview => this.preview.set(preview));
  }

  search(byIsbn: boolean) {
    const query = byIsbn ? null : this.queryControl.value.trim();
    const isbn = byIsbn ? this.isbnControl.value.trim() : null;
    if (!query && !isbn) return;

    this.searching.set(true);
    this.searchError.set(null);
    this.match.set(null);
    this.organizerService.search(this.providerControl.value, query, isbn).subscribe({
      next: results => {
        this.candidates.set(results);
        this.searching.set(false);
      },
      error: err => {
        this.searchError.set(typeof err.error === 'string' ? err.error : 'The search failed');
        this.searching.set(false);
      }
    });
  }

  pick(candidate: MetadataCandidate) {
    this.searching.set(true);
    this.organizerService.matchDetails(candidate).subscribe({
      next: match => {
        this.match.set(match);
        this.compareRows.set(this.buildCompare(match));
        this.searching.set(false);
      },
      error: err => {
        this.searchError.set(typeof err.error === 'string' ? err.error : 'Could not load the details');
        this.searching.set(false);
      }
    });
  }

  toggleRow(row: CompareRow) {
    this.compareRows.update(rows => rows.map(r => r === row ? {...r, use: !r.use} : r));
  }

  /** Copies the ticked fields from the match into the form; nothing is saved until Save */
  useSelected() {
    const match = this.match();
    if (!match) return;

    const patch: Record<string, string> = {};
    for (const row of this.compareRows().filter(r => r.use)) {
      patch[row.field] = row.incoming;
    }
    this.editForm.patchValue(patch);
    for (const [field, value] of Object.entries(patch)) this.sources[field] = {source: match.provider, value};
    // Fields with no box (ids, status, original title, …) come along whole
    const extra = this.extraFields(match.metadata);
    this.extra = {...this.extra, ...extra};
    for (const field of Object.keys(extra)) this.sources[field] = {source: match.provider, value: ''};
    if (match.metadata.tags?.length) {
      this.editForm.patchValue({tags: match.metadata.tags.join(', ')});
      this.sources['tags'] = {source: match.provider, value: match.metadata.tags.join(', ')};
    }
    if (match.metadata.illustrators?.length) {
      this.editForm.patchValue({illustrators: match.metadata.illustrators.join(', ')});
      this.sources['illustrators'] = {source: match.provider, value: match.metadata.illustrators.join(', ')};
    }
    this.providerIds[match.provider] = match.providerId;
    this.toastr.info(translate('import-edit-modal.match-used'));
    this.activeId = Tabs.General;
  }

  private buildCompare(match: MetadataMatch): CompareRow[] {
    const v = this.editForm.getRawValue();
    const m = match.metadata;
    const join = (list: string[] | null) => (list ?? []).join(', ');
    const rows: CompareRow[] = [
      {field: 'title', current: v.title ?? '', incoming: m.title ?? '', use: false},
      {field: 'series', current: v.series ?? '', incoming: m.series ?? '', use: false},
      {field: 'volume', current: v.volume ?? '', incoming: m.volume ?? '', use: false},
      {field: 'writers', current: v.writers ?? '', incoming: join(m.writers), use: false},
      {field: 'translators', current: v.translators ?? '', incoming: join(m.translators), use: false},
      {field: 'publisher', current: v.publisher ?? '', incoming: m.publisher ?? '', use: false},
      {field: 'releaseDate', current: v.releaseDate ?? '', incoming: m.releaseDate ?? '', use: false},
      {field: 'language', current: v.language ?? '', incoming: m.language ?? '', use: false},
      {field: 'isbn', current: v.isbn ?? '', incoming: m.isbn ?? '', use: false},
      {field: 'genres', current: v.genres ?? '', incoming: join(m.genres), use: false},
      {field: 'summary', current: v.summary ?? '', incoming: m.summary ?? '', use: false},
      {field: 'startYear', current: v.startYear ?? '', incoming: match.startYear ?? '', use: false},
    ];

    // Tick what the provider has and differs from now; leave the rest for the user to decide
    return rows
      .filter(r => r.incoming !== '')
      .map(r => ({...r, use: r.incoming.trim() !== r.current.trim()}));
  }

  refreshPreview() {
    this.organizerService.previewName(this.toDraft()).subscribe(preview => this.preview.set(preview));
  }

  changeTab(tab?: Tabs) {
    if (tab) this.activeId = tab;
  }

  close() {
    this.modal.close(false);
  }

  save() {
    if (this.isLibraryBook) {
      this.saving.set(true);
      this.organizerService.saveLibraryBook(this.toDraft()).subscribe({
        next: result => {
          this.saving.set(false);
          this.toastr.success(translate('import-edit-modal.library-saved'));
          for (const warning of result.warnings ?? []) this.toastr.warning(warning);
          this.modal.close(true);
        },
        error: err => {
          this.saving.set(false);
          this.toastr.error(err.error?.error ?? (typeof err.error === 'string' ? err.error : 'Could not save'));
        }
      });
      return;
    }

    this.organizerService.saveDraft(this.toDraft()).subscribe({
      next: () => this.modal.close(true),
      error: err => this.toastr.error(typeof err.error === 'string' ? err.error : 'Could not save')
    });
  }

  /** Turns two-part names round ("Hiro Ainana" ↔ "Ainana Hiro"), for names a source gave in the other order */
  swapNameOrder() {
    const writers = this.editForm.value.writers ?? '';
    const swapped = writers.split(',').map(w => w.trim()).filter(w => !!w).map(w => {
      const parts = w.split(/\s+/);
      return parts.length === 2 ? `${parts[1]} ${parts[0]}` : w;
    }).join(', ');
    this.editForm.patchValue({writers: swapped});
  }

  /** The details a form box does not show */
  private extraFields(m: BookMetadata): Partial<BookMetadata> {
    const shown = new Set(['title', 'series', 'volume', 'number', 'writers', 'translators', 'publisher', 'language',
      'releaseDate', 'summary', 'isbn', 'genres', 'tags', 'illustrators']);
    return Object.fromEntries(Object.entries(m).filter(([k, v]) => !shown.has(k) && v !== null && v !== undefined));
  }

  private toDraft(): ImportDraft {
    const v = this.editForm.getRawValue();
    const text = (value: string | null) => value && value.trim() !== '' ? value.trim() : null;
    const list = (value: string | null) => value && value.trim() !== ''
      ? value.split(',').map(x => x.trim()).filter(x => x !== '')
      : null;

    // A field still holding the value its source gave keeps that source; one changed since is a hand edit
    const sources: Record<string, string> = {};
    const values = v as Record<string, unknown>;
    for (const [field, value] of Object.entries(values)) {
      const known = this.sources[field];
      const now = String(value ?? '');
      if (known && (known.value === now || !(field in this.editForm.controls))) sources[field] = known.source;
      else if (known || now !== '') sources[field] = known ? 'manual' : (this.item?.hasMetadata ?? true ? 'file' : 'name');
    }
    for (const field of Object.keys(this.extra)) {
      if (this.sources[field]) sources[field] = this.sources[field].source;
    }

    return {
      relativePath: this.item?.relativePath ?? this.libraryBook()?.draft.relativePath ?? '',
      fileId: this.fileId,
      metadata: {
        ...this.extra,
        title: text(v.title), series: text(v.series), volume: text(v.volume), number: text(v.number),
        writers: list(v.writers), translators: list(v.translators), publisher: text(v.publisher),
        language: text(v.language), releaseDate: text(v.releaseDate), summary: text(v.summary),
        isbn: text(v.isbn), genres: list(v.genres), tags: list(v.tags), illustrators: list(v.illustrators),
      },
      sources,
      libraryId: this.libraryBook()?.libraryId ?? (v.libraryId === null ? null : Number(v.libraryId)),
      kind: v.kind === null || (v.kind as unknown) === '' ? null : Number(v.kind),
      startYear: text(v.startYear),
      edition: text(v.edition),
      providerIds: this.providerIds,
      saved: true,
    };
  }
}
