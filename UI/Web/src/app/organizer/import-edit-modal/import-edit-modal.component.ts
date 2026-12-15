import {NgTemplateOutlet, SlicePipe} from '@angular/common';
import {ChangeDetectionStrategy, Component, DestroyRef, inject, Input, OnInit, signal} from '@angular/core';
import {takeUntilDestroyed} from '@angular/core/rxjs-interop';
import {FormControl, FormGroup, ReactiveFormsModule} from '@angular/forms';
import {NgbActiveModal, NgbModal} from '@ng-bootstrap/ng-bootstrap';
import {RefreshModalComponent} from '../refresh-modal/refresh-modal.component';
import {ConfirmService} from '../../shared/confirm.service';
import {translate, TranslocoDirective} from '@jsverse/transloco';
import {ToastrService} from '@openng/ngx-toastr';
import {debounceTime, lastValueFrom, map, switchMap} from 'rxjs';
import {OrganizerService} from '../../_services/organizer.service';
import {LibraryService} from '../../_services/library.service';
import {
  BookKind, BookMetadata, FileDetails, ImportDraft, ImportItem, ImportNamePreview, LibraryBook, MetadataCandidate, MetadataMatch,
  MetadataProvider, MetadataSeries
} from '../../_models/organizer/import';
import {Library} from '../../_models/library/library';
import {Tabs} from '../../_models/tabs';
import {EditModalShellComponent} from '../../shared/edit-modal-shell/edit-modal-shell.component';
import {EditTabDirective} from '../../shared/_directive/edit-tab.directive';
import {SettingItemComponent} from '../../settings/_components/setting-item/setting-item.component';
import {FormFieldDirective} from '../../_directives/form-field.directive';
import {BytesPipe} from '../../_pipes/bytes.pipe';
import {ChapterService} from '../../_services/chapter.service';
import {UploadService} from '../../_services/upload.service';
import {CoverChooserConfigFactoryService, CoverImageChooserConfig} from '../../_services/cover-chooser-config-factory.service';
import {CoverImageChooserComponent} from '../../cards/cover-image-chooser/cover-image-chooser.component';
import {ActionFactoryService} from '../../_services/action-factory.service';
import {Action} from '../../_models/actionables/action';
import {ActionItem} from '../../_models/actionables/action-item';
import {Chapter} from '../../_models/chapter';
import {CompactNumberPipe} from '../../_pipes/compact-number.pipe';
import {DefaultDatePipe} from '../../_pipes/default-date.pipe';
import {UtcToLocalTimePipe} from '../../_pipes/utc-to-local-time.pipe';
import {ReadTimePipe} from '../../_pipes/read-time.pipe';

/** How a field is edited: one text, a comma-separated list, one value per line, a number, or "source: id" lines */
type FieldKind = 'text' | 'list' | 'lines' | 'number' | 'ids';

interface FieldSpec {
  key: string;
  kind: FieldKind;
  /** Suggested values (the field still takes any) */
  options?: string[];
}

/** The fields laid out on the General tab; every other field is listed in FIELD_TABS */
const GENERAL_FIELDS: FieldSpec[] = [
  {key: 'title', kind: 'text'}, {key: 'series', kind: 'text'}, {key: 'volume', kind: 'text'}, {key: 'number', kind: 'text'},
  // People one per line: a name may hold a comma ("Martin Luther King, Jr.")
  {key: 'writers', kind: 'lines'}, {key: 'translators', kind: 'lines'}, {key: 'publisher', kind: 'text'},
  {key: 'language', kind: 'text'}, {key: 'releaseDate', kind: 'text'}, {key: 'summary', kind: 'text'},
  {key: 'isbn', kind: 'text'}, {key: 'genres', kind: 'list'}, {key: 'tags', kind: 'list'}, {key: 'illustrators', kind: 'lines'},
];

/** Every other field the record keeps, by tab, so nothing in the database is hidden */
const FIELD_TABS: {tab: Tabs, fields: FieldSpec[]}[] = [
  {tab: Tabs.People, fields: [
    {key: 'coverArtists', kind: 'lines'}, {key: 'pencillers', kind: 'lines'}, {key: 'inkers', kind: 'lines'},
    {key: 'colorists', kind: 'lines'}, {key: 'letterers', kind: 'lines'}, {key: 'editors', kind: 'lines'},
    {key: 'characters', kind: 'lines'}, {key: 'teams', kind: 'lines'}, {key: 'locations', kind: 'lines'},
  ]},
  {tab: Tabs.Series, fields: [
    {key: 'seriesSort', kind: 'text'}, {key: 'localizedSeries', kind: 'text'}, {key: 'romanizedSeries', kind: 'text'},
    {key: 'otherSeriesNames', kind: 'lines'}, {key: 'count', kind: 'number'},
    {key: 'status', kind: 'text', options: ['ongoing', 'completed', 'hiatus', 'cancelled']},
    {key: 'seriesType', kind: 'text', options: ['manga', 'manhwa', 'manhua', 'light-novel', 'novel', 'comic', 'webtoon', 'oel']},
    {key: 'readingDirection', kind: 'text', options: ['rtl', 'ltr', 'vertical']},
    {key: 'storyArc', kind: 'text'}, {key: 'storyArcNumber', kind: 'text'},
  ]},
  {tab: Tabs.Metadata, fields: [
    {key: 'titleSort', kind: 'text'}, {key: 'imprint', kind: 'text'},
    {key: 'releaseFormat', kind: 'text', options: ['digital', 'print']}, {key: 'pageCount', kind: 'number'},
    {key: 'ageRating', kind: 'text', options: ['Everyone', 'Everyone 10+', 'Teen', 'Mature 17+', 'Adults Only 18+', 'Rating Pending']},
    {key: 'rating', kind: 'number'},
    {key: 'originalTitle', kind: 'text'}, {key: 'romanizedTitle', kind: 'text'}, {key: 'originalLanguage', kind: 'text'},
    {key: 'originalPublisher', kind: 'text'}, {key: 'originalReleaseDate', kind: 'text'},
  ]},
  {tab: Tabs.ExternalMetadataIds, fields: [
    {key: 'identifiers', kind: 'ids'}, {key: 'webLinks', kind: 'lines'},
  ]},
];

const ALL_FIELDS: FieldSpec[] = [...GENERAL_FIELDS, ...FIELD_TABS.flatMap(t => t.fields)];

/** Where a field stands with the file: in it, different in it, not in it yet, or a field the format cannot hold */
export interface FieldMarker {
  kind: 'in-file' | 'different' | 'will-write' | 'record-only';
  text: string;
  source: string | null;
}

interface CompareRow {
  field: string;
  current: string;
  incoming: string;
  use: boolean;
}

import {suggestLibrary} from '../library-suggestion';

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
    FormFieldDirective, BytesPipe, SlicePipe, NgTemplateOutlet, CoverImageChooserComponent, CompactNumberPipe, DefaultDatePipe,
    UtcToLocalTimePipe, ReadTimePipe]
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
  /** Kavita's own record of the book (its chapter): cover, pages, words, reading time */
  chapter = signal<Chapter | null>(null);
  chooserConfig = signal<CoverImageChooserConfig>({});
  private selectedCover = '';
  private coverDirty = false;
  /** Kavita's tasks for the book (mark as read, delete, download, …) */
  tasks = signal<ActionItem<Chapter>[]>([]);
  private readonly chapterService = inject(ChapterService);
  private readonly uploadService = inject(UploadService);
  private readonly coverChooserConfigFactory = inject(CoverChooserConfigFactoryService);
  private readonly actionFactoryService = inject(ActionFactoryService);
  private readonly ngbModal = inject(NgbModal);
  private readonly confirmService = inject(ConfirmService);
  saving = signal(false);

  get isLibraryBook() {
    return this.fileId !== null;
  }

  get fileName() {
    return this.fileLabel.split('/').pop() ?? this.fileLabel;
  }

  get fileLabel() {
    return this.item?.relativePath ?? this.libraryBook()?.draft.relativePath ?? '';
  }

  protected readonly Tabs = Tabs;
  protected readonly Action = Action;
  protected readonly fieldTabs = FIELD_TABS;
  /** What the file holds now and which fields its format can hold */
  fileDetails = signal<FileDetails | null>(null);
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
  /** A series result opened to pick one of its volumes */
  openSeries = signal<MetadataSeries | null>(null);
  compareRows = signal<CompareRow[]>([]);
  /** What the last "use" put into the form, and on which tab */
  usedFields = signal<{field: string, tab: string}[] | null>(null);
  /** Replace what is there, fill only the gaps, or choose field by field */
  matchMode = new FormControl<'replace' | 'fill' | 'pick'>('replace', {nonNullable: true});
  /** Lists (genres, tags, people, links) keep what they have and gain what is new */
  mergeLists = new FormControl<boolean>(true, {nonNullable: true});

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

  constructor() {
    // Boxes for every field outside the General tab
    for (const field of FIELD_TABS.flatMap(t => t.fields)) {
      (this.editForm as unknown as FormGroup).addControl(field.key, new FormControl<string>(''));
    }
  }

  /** A record value as the box shows it */
  private toForm(value: unknown, kind: FieldKind): string {
    if (value === null || value === undefined) return '';
    if (kind === 'list') return (value as string[]).join(', ');
    if (kind === 'lines') return (value as string[]).join('\n');
    if (kind === 'ids') return Object.entries(value as Record<string, string>).map(([k, v]) => `${k}: ${v}`).join('\n');
    return String(value);
  }

  /** A box's text as the record keeps it */
  private fromForm(text: string | null | undefined, kind: FieldKind): unknown {
    const value = (text ?? '').trim();
    if (value === '') return null;
    if (kind === 'list') return value.split(',').map(x => x.trim()).filter(x => x !== '');
    if (kind === 'lines') return value.split('\n').map(x => x.trim()).filter(x => x !== '');
    if (kind === 'number') {
      const n = Number(value);
      return Number.isFinite(n) ? n : null;
    }
    if (kind === 'ids') {
      const ids: Record<string, string> = {};
      for (const line of value.split('\n')) {
        const at = line.indexOf(':');
        if (at > 0 && line.slice(at + 1).trim() !== '') ids[line.slice(0, at).trim()] = line.slice(at + 1).trim();
      }
      return Object.keys(ids).length > 0 ? ids : null;
    }
    return value;
  }

  /** What an empty sort name comes out as */
  automatic(key: string) {
    const value = key === 'seriesSort' ? this.preview()?.seriesSort : key === 'titleSort' ? this.preview()?.titleSort : null;
    return value ? translate('import-edit-modal.automatic', {value}) : '';
  }

  /** Where this field stands with the file, and where its value came from */
  marker(key: string): FieldMarker | null {
    const spec = ALL_FIELDS.find(f => f.key === key);
    const file = this.fileDetails();
    if (!spec || !file) return null;

    const value = this.fromForm(this.editForm.get(key)?.value, spec.kind);
    const known = this.sources[key];
    const now = String(this.editForm.get(key)?.value ?? '');
    const source = known ? (known.value === now ? known.source : 'manual') : null;
    if (value === null) return null;

    if (!file.holds.includes(key)) {
      return {kind: 'record-only', text: translate('import-edit-modal.marker-record-only', {format: file.format}), source};
    }

    const inFile = (file.current as Record<string, unknown> | null)?.[key];
    const normal = (x: unknown) => String(x).toLowerCase().replace(/[\s\-_.,'’]+/g, ' ').trim();
    if (inFile === null || inFile === undefined || (Array.isArray(inFile) && inFile.length === 0)) {
      return {kind: 'will-write', text: translate('import-edit-modal.marker-will-write'), source};
    }

    let same: boolean;
    if (spec.kind === 'list' || spec.kind === 'lines') {
      const have = new Set((inFile as string[]).map(normal));
      same = (value as string[]).every(v => have.has(normal(v)));
    } else if (spec.kind === 'ids') {
      const have = inFile as Record<string, string>;
      same = Object.entries(value as Record<string, string>).every(([k, v]) => have[k] === v);
    } else if (spec.kind === 'number' || key === 'volume') {
      same = Math.abs(Number(value) - Number(inFile)) <= (key === 'rating' ? 1 : 0) || normal(value) === normal(inFile);
    } else if (key === 'releaseDate') {
      same = String(inFile).startsWith(String(value)) || String(value).startsWith(String(inFile));
    } else {
      same = normal(value) === normal(inFile);
    }

    if (same) return {kind: 'in-file', text: translate('import-edit-modal.marker-in-file'), source};

    const shown = Array.isArray(inFile) ? inFile.join(', ')
      : typeof inFile === 'object' ? Object.entries(inFile as Record<string, string>).map(([k, v]) => `${k}: ${v}`).join(', ')
      : String(inFile);
    return {kind: 'different', text: translate('import-edit-modal.marker-different', {value: shown.length > 80 ? shown.slice(0, 80) + '…' : shown}), source};
  }

  /** Kavita's chapter for a library book: its cover picker and its tasks */
  private loadKavitaBook(book: LibraryBook) {
    this.libraryService.getLibraryType(book.libraryId).pipe(
      switchMap(type => this.chapterService.getChapterMetadata(book.chapterId).pipe(map(chapter => ({type, chapter})))),
      takeUntilDestroyed(this.destroyRef)
    ).subscribe(({type, chapter}) => {
      this.chapter.set(chapter);
      this.chooserConfig.set(this.coverChooserConfigFactory.forChapter(chapter, type, book.seriesId));
      // Edit and this editor are left out: this is the editor
      this.tasks.set(this.actionFactoryService.getActionablesForSettingsPage(
        this.actionFactoryService.getChapterActions(book.seriesId, book.libraryId, type),
        [Action.Edit, Action.IncognitoRead, Action.AddToReadingList]));
    });
  }

  /** Asks this book's provider again by its saved id; when that is saved, this editor closes (its details changed) */
  refresh() {
    const ref = this.ngbModal.open(RefreshModalComponent, {size: 'xl', scrollable: true});
    ref.componentInstance.fileIds = [this.fileId!];
    ref.closed.subscribe(saved => {
      if (saved === true) this.modal.close(true);
    });
  }

  handleCoverChanged(event: {isDirty: boolean; fileName: string}) {
    this.coverDirty = event.isDirty;
    this.selectedCover = event.fileName;
  }

  handleCoverReset() {
    this.chooserConfig.set({...this.chooserConfig(), isLocked: false});
  }

  runTask(task: ActionItem<Chapter>) {
    const chapter = this.chapter();
    if (!chapter) return;
    task.callback(task, chapter).subscribe(result => {
      // A deleted book closes its editor
      if (result.effect === 'remove') this.modal.close(true);
    });
  }

  /** "RanobeDB", "typed by hand", "from the file" */
  sourceLabel(source: string | null) {
    if (!source) return '';
    if (source === 'manual' || source === 'file' || source === 'name' || source === 'record') return translate('import-edit-modal.source-' + source);
    return this.providers().find(p => p.id === source)?.name ?? source;
  }

  ngOnInit() {
    this.libraryService.getLibraries().pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(libraries => {
        this.libraries.set(libraries);
        this.suggestLibrary();
      });
    this.organizerService.getProviders().pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(providers => this.providers.set(providers));

    const draft$ = this.isLibraryBook
      ? this.organizerService.getLibraryBook(this.fileId!).pipe(map(book => {
          this.libraryBook.set(book);
          this.loadKavitaBook(book);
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
        writers: (m.writers ?? []).join('\n'), translators: (m.translators ?? []).join('\n'),
        publisher: m.publisher ?? '', language: m.language ?? '', releaseDate: m.releaseDate ?? '',
        summary: m.summary ?? '', isbn: m.isbn ?? '', genres: (m.genres ?? []).join(', '),
        tags: (m.tags ?? []).join(', '), illustrators: (m.illustrators ?? []).join('\n'),
        libraryId: draft.libraryId, kind: draft.kind, startYear: draft.startYear ?? '', edition: draft.edition ?? '',
      });
      const generic: Record<string, string> = {};
      for (const field of FIELD_TABS.flatMap(t => t.fields)) {
        generic[field.key] = this.toForm((m as unknown as Record<string, unknown>)[field.key], field.kind);
      }
      this.editForm.patchValue(generic as never);
      this.fileDetails.set(draft.file ?? null);
      this.providerIds = {...(draft.providerIds ?? {})};
      this.extra = this.extraFields(m);
      const values = this.editForm.getRawValue() as Record<string, unknown>;
      for (const [field, source] of Object.entries(draft.sources ?? {})) {
        this.sources[field] = {source, value: String(values[field] ?? '')};
      }
      // A value with no recorded source came with the book: from its saved record, its file, or its file name
      const origin = this.libraryBook()?.hasRecord ? 'record' : (this.item && !this.item.hasMetadata ? 'name' : 'file');
      for (const [field, value] of Object.entries(values)) {
        const text = String(value ?? '');
        if (!this.sources[field] && text !== '' && field in this.editForm.controls) this.sources[field] = {source: origin, value: text};
      }
      this.queryControl.setValue(m.series ?? m.title ?? '');
      this.isbnControl.setValue(m.isbn ?? '');
      if (this.isLibraryBook) this.editForm.controls.libraryId.disable({emitEvent: false});
      this.loading.set(false);
      this.suggestLibrary();
      this.refreshPreview();
    }});

    // A new mode re-ticks the rows from the match
    for (const control of [this.matchMode, this.mergeLists] as FormControl<unknown>[]) {
      control.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
        const match = this.match();
        if (match) this.compareRows.set(this.buildCompare(match));
      });
    }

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
    this.openSeries.set(null);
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
    // A whole series: list its volumes so this book's one can be picked
    if (candidate.hasVolumes) {
      this.searching.set(true);
      this.organizerService.getSeries(candidate.provider, candidate.providerId, this.editForm.value.language || 'en').subscribe({
        next: series => {
          this.openSeries.set(series);
          this.searching.set(false);
        },
        error: err => {
          this.searchError.set(typeof err.error === 'string' ? err.error : 'Could not load the series');
          this.searching.set(false);
        }
      });
      return;
    }

    this.openSeries.set(null);
    this.searching.set(true);
    this.organizerService.matchDetails(candidate).subscribe({
      next: match => {
        this.match.set(match);
        this.usedFields.set(null);
        this.compareRows.set(this.buildCompare(match));
        this.searching.set(false);
      },
      error: err => {
        this.searchError.set(typeof err.error === 'string' ? err.error : 'Could not load the details');
        this.searching.set(false);
      }
    });
  }

  /** Series details only, for a book that is none of the listed volumes */
  pickSeriesOnly(series: MetadataSeries) {
    this.openSeries.set(null);
    this.pick({provider: series.provider, providerId: series.providerId, title: series.title} as MetadataCandidate);
  }

  /** True for the volume with this book's volume number */
  isThisVolume(book: MetadataCandidate) {
    const volume = (this.editForm.value.volume ?? '').trim();
    return !!volume && !!book.volume && Number(book.volume) === Number(volume);
  }

  toggleRow(row: CompareRow) {
    this.compareRows.update(rows => rows.map(r => r === row ? {...r, use: !r.use} : r));
  }

  /**
   * Copies the ticked fields from the match into the form, and lists what went where (many fields are on tabs other
   * than General). Nothing is written to the file until Save.
   */
  /** A book from Import with no library yet gets the one that fits what the provider says it is; it can be changed */
  private suggestLibrary() {
    const library = this.editForm.controls.libraryId;
    if (this.isLibraryBook || this.loading() || library.value != null) return;
    const type = String((this.editForm.getRawValue() as Record<string, unknown>)['seriesType'] ?? '');
    const suggested = suggestLibrary(this.libraries(), type);
    if (suggested !== null) library.setValue(suggested);
  }

  useSelected() {
    const match = this.match();
    if (!match) return;

    const ticked = this.compareRows().filter(r => r.use);
    const patch: Record<string, string> = {};
    for (const row of ticked) {
      patch[row.field] = row.incoming;
      this.sources[row.field] = {source: match.provider, value: row.incoming};
    }
    this.editForm.patchValue(patch as never);
    // Anything the form has no box for comes along whole
    this.extra = {...this.extra, ...this.extraFields(match.metadata)};
    this.providerIds[match.provider] = match.providerId;

    this.suggestLibrary();

    this.usedFields.set(ticked.map(r => ({field: r.field, tab: this.tabOf(r.field)})));
    // "Now" shows the form as it is now; what is left are only the fields not taken
    this.compareRows.set(this.buildCompare(match));
  }

  /** The tab a field is on, by name */
  private tabOf(field: string) {
    const group = FIELD_TABS.find(t => t.fields.some(f => f.key === field));
    if (field === 'startYear') return translate('tabs.' + Tabs.Folder);
    return translate('tabs.' + (group?.tab ?? Tabs.General));
  }

  /** "Time-Travel", "time travel" and "TIME TRAVEL" are the same word */
  private wordKey(value: string) {
    return value.toLowerCase().normalize('NFKD').replace(/[^\p{L}\p{N}]+/gu, '');
  }

  /** A list with the new values added that it does not already have; ids keep the current one unless replacing */
  private mergeValues(current: string, incoming: string, kind: FieldKind, keepCurrent: boolean) {
    if (kind === 'ids') {
      const now = (this.fromForm(current, 'ids') ?? {}) as Record<string, string>;
      const add = (this.fromForm(incoming, 'ids') ?? {}) as Record<string, string>;
      return this.toForm(keepCurrent ? {...add, ...now} : {...now, ...add}, 'ids');
    }

    const now = (this.fromForm(current, kind) ?? []) as string[];
    const seen = new Set(now.map(v => this.wordKey(v)));
    const added = ((this.fromForm(incoming, kind) ?? []) as string[]).filter(v => {
      const key = this.wordKey(v);
      if (seen.has(key)) return false;
      seen.add(key);
      return true;
    });
    return this.toForm([...now, ...added], kind);
  }

  /**
   * One row per field the match gives that differs from now. Replace ticks them all; Fill gaps ticks only empty
   * fields (and lists, which then gain the new values); Choose ticks none. With "merge lists", lists keep what they
   * have and add what is new.
   */
  private buildCompare(match: MetadataMatch): CompareRow[] {
    const mode = this.matchMode.value;
    const merge = this.mergeLists.value;
    const rows: CompareRow[] = [];
    for (const field of [...ALL_FIELDS, {key: 'startYear', kind: 'text' as FieldKind}]) {
      const current = String(this.editForm.get(field.key)?.value ?? '');
      const raw = field.key === 'startYear' ? match.startYear : (match.metadata as unknown as Record<string, unknown>)[field.key];
      let incoming = this.toForm(raw, field.kind);
      if (incoming.trim() === '') continue;

      const isList = field.kind === 'list' || field.kind === 'lines' || field.kind === 'ids';
      if (isList && merge && current.trim() !== '') incoming = this.mergeValues(current, incoming, field.kind, mode === 'fill');
      if (incoming.trim() === current.trim()) continue;

      const empty = current.trim() === '';
      const use = mode === 'replace' || (mode === 'fill' && (empty || (isList && merge)));
      rows.push({field: field.key, current, incoming, use});
    }

    return rows;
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

  async save() {
    // A match left open with fields ticked: ask, so a result that was only looked at cannot overwrite anything
    const match = this.match();
    const ticked = this.compareRows().filter(r => r.use).length;
    if (match && ticked > 0) {
      const take = await this.confirmService.confirm(translate('import-edit-modal.save-take-match',
        {count: ticked, provider: this.providers().find(p => p.id === match.provider)?.name ?? match.provider}));
      if (!take) return;
      this.useSelected();
    }

    if (this.isLibraryBook) {
      this.saving.set(true);
      try {
        const result = await lastValueFrom(this.organizerService.saveLibraryBook(this.toDraft()));
        // A new cover is Kavita's own; it goes only once the book is saved, and its own error is shown
        await this.saveCover();
        this.toastr.success(translate('import-edit-modal.library-saved'));
        for (const warning of result.warnings ?? []) this.toastr.warning(warning);
        this.modal.close(true);
      } catch (err) {
        const e = err as {error?: {error?: string} | string};
        this.toastr.error(typeof e.error === 'string' ? e.error : (e.error?.error ?? translate('import-edit-modal.save-failed')));
      } finally {
        this.saving.set(false);
      }
      return;
    }

    try {
      await lastValueFrom(this.organizerService.saveDraft(this.toDraft()));
      this.modal.close(true);
    } catch (err) {
      const e = err as {error?: unknown};
      this.toastr.error(typeof e.error === 'string' ? e.error : translate('import-edit-modal.save-failed'));
    }
  }

  /** Uploads a chosen cover to Kavita, locked so a scan keeps it; a failure is shown, the book's details stay saved */
  private async saveCover() {
    const book = this.libraryBook();
    if (!book || !this.coverDirty) return;
    try {
      await lastValueFrom(this.uploadService.updateChapterCoverImage(book.chapterId, this.selectedCover, true));
      this.coverDirty = false;
    } catch {
      this.toastr.error(translate('import-edit-modal.cover-failed'));
    }
  }

  /** Turns two-part names round ("Hiro Ainana" ↔ "Ainana Hiro"), for names a source gave in the other order */
  swapNameOrder() {
    const writers = this.editForm.value.writers ?? '';
    const swapped = writers.split('\n').map(w => w.trim()).filter(w => !!w).map(w => {
      const parts = w.split(/\s+/);
      return parts.length === 2 ? `${parts[1]} ${parts[0]}` : w;
    }).join('\n');
    this.editForm.patchValue({writers: swapped});
  }

  /** The details a form box does not show */
  private extraFields(m: BookMetadata): Partial<BookMetadata> {
    const shown = new Set(ALL_FIELDS.map(f => f.key));
    return Object.fromEntries(Object.entries(m).filter(([k, v]) => !shown.has(k) && v !== null && v !== undefined));
  }

  private toDraft(): ImportDraft {
    const v = this.editForm.getRawValue();
    const text = (value: string | null) => value && value.trim() !== '' ? value.trim() : null;
    const list = (value: string | null) => value && value.trim() !== ''
      ? value.split(',').map(x => x.trim()).filter(x => x !== '')
      : null;
    const lines = (value: string | null) => (this.fromForm(value, 'lines') as string[] | null);

    // A field still holding the value its source gave keeps that source; one changed since is a hand edit
    const sources: Record<string, string> = {};
    const values = v as Record<string, unknown>;
    for (const [field, value] of Object.entries(values)) {
      // Library, kind, start year and edition are how the book is filed, not details with a source
      if (!ALL_FIELDS.some(f => f.key === field)) continue;
      const known = this.sources[field];
      const now = String(value ?? '');
      // Still as it came: its source; changed or typed since: by hand
      if (known && (known.value === now || !(field in this.editForm.controls))) sources[field] = known.source;
      else if (now !== '') sources[field] = 'manual';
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
        writers: lines(v.writers), translators: lines(v.translators), publisher: text(v.publisher),
        language: text(v.language), releaseDate: text(v.releaseDate), summary: text(v.summary),
        isbn: text(v.isbn), genres: list(v.genres), tags: list(v.tags), illustrators: lines(v.illustrators),
        ...Object.fromEntries(FIELD_TABS.flatMap(t => t.fields)
          .map(f => [f.key, this.fromForm((v as unknown as Record<string, string>)[f.key], f.kind)])),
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
