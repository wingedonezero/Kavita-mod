import {ChangeDetectionStrategy, Component, computed, DestroyRef, inject, Input, OnInit, signal} from '@angular/core';
import {takeUntilDestroyed} from '@angular/core/rxjs-interop';
import {FormControl, FormGroup, ReactiveFormsModule} from '@angular/forms';
import {NgbActiveModal, NgbModal} from '@ng-bootstrap/ng-bootstrap';
import {translate, TranslocoDirective} from '@jsverse/transloco';
import {ToastrService} from '@openng/ngx-toastr';
import {lastValueFrom} from 'rxjs';
import {OrganizerService} from '../../_services/organizer.service';
import {SeriesService} from '../../_services/series.service';
import {BookMetadata, ImportDraft, LibraryBook, LibrarySeries} from '../../_models/organizer/import';
import {Tabs} from '../../_models/tabs';
import {EditModalShellComponent} from '../../shared/edit-modal-shell/edit-modal-shell.component';
import {EditTabDirective} from '../../shared/_directive/edit-tab.directive';
import {SettingItemComponent} from '../../settings/_components/setting-item/setting-item.component';
import {ImportEditModalComponent} from '../import-edit-modal/import-edit-modal.component';
import {ImportSeriesModalComponent} from '../import-series-modal/import-series-modal.component';
import {RefreshModalComponent} from '../refresh-modal/refresh-modal.component';
import {ModalService} from '../../_services/modal.service';
import {EditSeriesModalComponent} from '../../cards/_modals/edit-series-modal/edit-series-modal.component';

type Kind = 'text' | 'list' | 'lines' | 'number';

interface SeriesField {
  key: string;
  kind: Kind;
  options?: string[];
}

/** The fields a whole series shares; each is kept on every book, so a change is written to the ticked books */
const SERIES_FIELDS: SeriesField[] = [
  {key: 'series', kind: 'text'}, {key: 'seriesSort', kind: 'text'}, {key: 'localizedSeries', kind: 'text'},
  {key: 'romanizedSeries', kind: 'text'}, {key: 'otherSeriesNames', kind: 'lines'},
  // One per line: a name can hold a comma ("Martin Luther King, Jr.")
  {key: 'writers', kind: 'lines'}, {key: 'publisher', kind: 'text'}, {key: 'imprint', kind: 'text'},
  {key: 'language', kind: 'text'}, {key: 'originalLanguage', kind: 'text'}, {key: 'originalPublisher', kind: 'text'},
  {key: 'status', kind: 'text', options: ['ongoing', 'completed', 'hiatus', 'cancelled']},
  {key: 'count', kind: 'number'},
  {key: 'seriesType', kind: 'text', options: ['manga', 'manhwa', 'manhua', 'light-novel', 'novel', 'comic', 'webtoon', 'oel']},
  {key: 'readingDirection', kind: 'text', options: ['rtl', 'ltr', 'vertical']},
  {key: 'ageRating', kind: 'text', options: ['Everyone', 'Everyone 10+', 'Teen', 'Mature 17+', 'Adults Only 18+', 'Rating Pending']},
  {key: 'genres', kind: 'list'}, {key: 'tags', kind: 'list'},
];

interface BookRow {
  book: LibraryBook;
  name: string;
  ticked: boolean;
  outcome?: {ok: boolean, text: string};
}

/**
 * Kavita-mod: the organizer's editor for a series already in a library. Series-wide fields are kept on each book, so
 * a change here is written to the ticked books (all, by default), renaming and moving them as their names change.
 * The Books tab matches, refreshes or edits just the ticked books. Kavita's own series window stays for what only it
 * has (related series, collections, the series cover).
 */
@Component({
  selector: 'app-series-edit-modal',
  templateUrl: './series-edit-modal.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, TranslocoDirective, EditModalShellComponent, EditTabDirective, SettingItemComponent]
})
export class SeriesEditModalComponent implements OnInit {
  protected readonly modal = inject(NgbActiveModal);
  private readonly ngbModal = inject(NgbModal);
  private readonly modalService = inject(ModalService);
  private readonly organizerService = inject(OrganizerService);
  private readonly seriesService = inject(SeriesService);
  private readonly toastr = inject(ToastrService);
  private readonly destroyRef = inject(DestroyRef);

  @Input({required: true}) seriesId!: number;

  protected readonly Tabs = Tabs;
  protected readonly fields = SERIES_FIELDS;
  activeId = Tabs.General;
  series = signal<LibrarySeries | null>(null);
  rows = signal<BookRow[]>([]);
  saving = signal(false);
  changed = false;
  form = new FormGroup<Record<string, FormControl<string>>>({startYear: new FormControl('', {nonNullable: true})});
  /** What each field was when the editor opened: one shared value, or the values that vary */
  private initial: Record<string, string> = {};
  varies = signal<Record<string, string[]>>({});

  ticked = computed(() => this.rows().filter(r => r.ticked));

  constructor() {
    for (const field of SERIES_FIELDS) this.form.addControl(field.key, new FormControl('', {nonNullable: true}));
  }

  ngOnInit() {
    this.load();
  }

  private load() {
    this.organizerService.getLibrarySeries(this.seriesId).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: series => {
        this.series.set(series);
        this.rows.set(series.books.map(book => ({book, name: book.draft.relativePath.split('/').pop() ?? book.draft.relativePath, ticked: true})));
        this.fillForm();
      },
      error: err => this.toastr.error(typeof err.error === 'string' ? err.error : 'Could not read the series'),
    });
  }

  /** Each field as the books have it: one value when they agree; a list joins every book's values */
  private fillForm() {
    const books = this.rows().map(r => r.book.draft);
    const varies: Record<string, string[]> = {};
    const values: Record<string, string> = {};
    for (const field of [...SERIES_FIELDS, {key: 'startYear', kind: 'text' as Kind}]) {
      const each = books.map(d => field.key === 'startYear' ? (d.startYear ?? '') : this.toText((d.metadata as unknown as Record<string, unknown>)[field.key], field.kind));
      if (field.kind === 'list' || field.kind === 'lines') {
        const all: string[] = [];
        const seen = new Set<string>();
        for (const text of each) {
          for (const value of this.split(text, field.kind)) {
            if (!seen.has(this.wordKey(value))) {
              seen.add(this.wordKey(value));
              all.push(value);
            }
          }
        }
        values[field.key] = this.join(all, field.kind);
      } else {
        const distinct = [...new Set(each.filter(v => v !== ''))];
        values[field.key] = distinct.length === 1 && each.every(v => v === distinct[0]) ? distinct[0] : '';
        if (distinct.length > 1 || (distinct.length === 1 && each.some(v => v === ''))) varies[field.key] = distinct;
      }
    }
    this.initial = values;
    this.varies.set(varies);
    this.form.patchValue(values);
  }

  /** The books whose series-wide fields would change, with each book's new details */
  private buildDrafts(): ImportDraft[] {
    const now = this.form.getRawValue() as Record<string, string>;
    const drafts: ImportDraft[] = [];
    for (const row of this.ticked()) {
      const draft = row.book.draft;
      const metadata = {...draft.metadata} as unknown as Record<string, unknown>;
      const sources = {...(draft.sources ?? {})};
      let startYear = draft.startYear;
      let changed = false;

      for (const field of [...SERIES_FIELDS, {key: 'startYear', kind: 'text' as Kind}]) {
        const was = this.initial[field.key] ?? '';
        const is = (now[field.key] ?? '').trim();
        if (is === was.trim()) continue;

        if (field.key === 'startYear') {
          // Emptied: the shared start year is taken away
          if (is !== (startYear ?? '')) {
            startYear = is === '' ? null : is;
            changed = true;
          }
          continue;
        }

        if (field.kind === 'list' || field.kind === 'lines') {
          // What was taken away is taken from every ticked book; what was added is added to each
          const removed = new Set(this.split(was, field.kind).map(v => this.wordKey(v)));
          for (const value of this.split(is, field.kind)) removed.delete(this.wordKey(value));
          const own = ((metadata[field.key] as string[] | null) ?? []).filter(v => !removed.has(this.wordKey(v)));
          const seen = new Set(own.map(v => this.wordKey(v)));
          for (const value of this.split(is, field.kind)) {
            if (!seen.has(this.wordKey(value))) {
              seen.add(this.wordKey(value));
              own.push(value);
            }
          }
          const before = JSON.stringify(metadata[field.key] ?? []);
          metadata[field.key] = own.length > 0 ? own : null;
          if (JSON.stringify(metadata[field.key] ?? []) !== before) {
            changed = true;
            sources[field.key] = 'manual';
          }
        } else {
          // A shared value emptied is taken away from every ticked book ("Varies" left empty changed nothing above)
          const value = is === '' ? null : field.kind === 'number' ? Number(is) : is;
          if ((metadata[field.key] ?? null) !== value) {
            metadata[field.key] = value;
            sources[field.key] = 'manual';
            changed = true;
          }
        }
      }

      if (changed) drafts.push({...draft, metadata: metadata as unknown as BookMetadata, sources, startYear, file: null});
    }

    return drafts;
  }

  async save() {
    const drafts = this.buildDrafts();
    if (drafts.length === 0) {
      this.toastr.info(translate('series-edit-modal.nothing-to-save'));
      return;
    }

    this.saving.set(true);
    try {
      const results = await lastValueFrom(this.organizerService.saveLibraryBooks(drafts));
      const ok = results.filter(r => r.result.success).length;
      this.changed = this.changed || ok > 0;
      if (ok === results.length) {
        this.toastr.success(translate('series-edit-modal.saved', {count: ok}));
        this.modal.close(true);
      } else {
        const byPath = new Map(results.map(r => [r.relativePath, r.result]));
        this.rows.update(rows => rows.map(row => {
          const result = byPath.get(row.book.draft.relativePath);
          return result ? {...row, outcome: {ok: result.success, text: result.success ? translate('series-edit-modal.saved-one') : (result.error ?? '')}} : row;
        }));
        this.toastr.warning(translate('series-edit-modal.saved-some', {count: ok, left: results.length - ok}));
        this.activeId = Tabs.Books;
      }
    } catch {
      this.toastr.error(translate('series-edit-modal.save-failed'));
    } finally {
      this.saving.set(false);
    }
  }

  // Books tab

  toggle(row: BookRow) {
    this.rows.update(rows => rows.map(r => r === row ? {...r, ticked: !r.ticked} : r));
  }

  tickAll(ticked: boolean) {
    this.rows.update(rows => rows.map(r => ({...r, ticked})));
  }

  /** Pairs the ticked books with a provider's volumes */
  matchTicked() {
    const ref = this.ngbModal.open(ImportSeriesModalComponent, {size: 'xl', scrollable: true});
    ref.componentInstance.librarySeriesId = this.seriesId;
    ref.componentInstance.onlyFileIds = this.ticked().map(r => r.book.draft.fileId!);
    ref.closed.subscribe(saved => this.afterChild(saved));
  }

  /** Asks the ticked books' providers again by their saved ids */
  refreshTicked() {
    const ref = this.ngbModal.open(RefreshModalComponent, {size: 'xl', scrollable: true});
    ref.componentInstance.seriesId = this.seriesId;
    ref.componentInstance.onlyFileIds = this.ticked().map(r => r.book.draft.fileId!);
    ref.closed.subscribe(saved => this.afterChild(saved));
  }

  editBook(row: BookRow) {
    const ref = this.ngbModal.open(ImportEditModalComponent, {size: 'xl', scrollable: true});
    ref.componentInstance.fileId = row.book.draft.fileId;
    ref.closed.subscribe(saved => this.afterChild(saved));
  }

  /** Kavita's own series window: related series, collections, the series cover */
  openKavitaSeries() {
    this.seriesService.getSeries(this.seriesId).subscribe(series => {
      // Kavita 0.9.2's series window takes its series as a signal input, which only Kavita's modal service can set
      const ref = this.modalService.open(EditSeriesModalComponent, {size: 'xl', scrollable: true});
      ref.setInput('series', series);
      // Saved there (e.g. a new name or sort name): show it here too
      ref.closed.subscribe((result: {success?: boolean} | undefined) => this.afterChild(result?.success === true));
    });
  }

  /** A child window that saved changed the books: read them again */
  private afterChild(saved: unknown) {
    if (saved !== true) return;
    this.changed = true;
    this.load();
  }

  changeTab(tab?: Tabs) {
    if (tab) this.activeId = tab;
  }

  close() {
    this.modal.close(this.changed);
  }

  private toText(value: unknown, kind: Kind) {
    if (value === null || value === undefined) return '';
    if (Array.isArray(value)) return this.join(value as string[], kind);
    return String(value);
  }

  private split(text: string, kind: Kind) {
    return (text ?? '').split(kind === 'lines' ? '\n' : ',').map(v => v.trim()).filter(v => v !== '');
  }

  private join(values: string[], kind: Kind) {
    return values.join(kind === 'lines' ? '\n' : ', ');
  }

  private wordKey(value: string) {
    return value.toLowerCase().normalize('NFKD').replace(/[^\p{L}\p{N}]+/gu, '');
  }
}
