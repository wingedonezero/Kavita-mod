import {ChangeDetectionStrategy, Component, DestroyRef, inject, Input, OnInit, signal} from '@angular/core';
import {takeUntilDestroyed} from '@angular/core/rxjs-interop';
import {FormControl, FormGroup, ReactiveFormsModule} from '@angular/forms';
import {NgbActiveModal} from '@ng-bootstrap/ng-bootstrap';
import {TranslocoDirective} from '@jsverse/transloco';
import {ToastrService} from '@openng/ngx-toastr';
import {debounceTime, switchMap} from 'rxjs';
import {OrganizerService} from '../../_services/organizer.service';
import {LibraryService} from '../../_services/library.service';
import {BookKind, ImportDraft, ImportItem, ImportNamePreview} from '../../_models/organizer/import';
import {Library} from '../../_models/library/library';
import {Tabs} from '../../_models/tabs';
import {EditModalShellComponent} from '../../shared/edit-modal-shell/edit-modal-shell.component';
import {EditTabDirective} from '../../shared/_directive/edit-tab.directive';
import {SettingItemComponent} from '../../settings/_components/setting-item/setting-item.component';
import {FormFieldDirective} from '../../_directives/form-field.directive';
import {BytesPipe} from '../../_pipes/bytes.pipe';

/**
 * Kavita-mod: edit the details of a file waiting in Import, choose its library and see the name it would get.
 * Saves a draft only; nothing is written to the file until Apply.
 */
@Component({
  selector: 'app-import-edit-modal',
  templateUrl: './import-edit-modal.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, TranslocoDirective, EditModalShellComponent, EditTabDirective, SettingItemComponent,
    FormFieldDirective, BytesPipe]
})
export class ImportEditModalComponent implements OnInit {
  protected readonly modal = inject(NgbActiveModal);
  private readonly organizerService = inject(OrganizerService);
  private readonly libraryService = inject(LibraryService);
  private readonly toastr = inject(ToastrService);
  private readonly destroyRef = inject(DestroyRef);

  @Input({required: true}) item!: ImportItem;

  protected readonly Tabs = Tabs;
  protected readonly kinds = [BookKind.Volume, BookKind.SeriesBook, BookKind.Chapter, BookKind.Issue, BookKind.Single];
  activeId = Tabs.General;
  loading = signal(true);
  libraries = signal<Library[]>([]);
  preview = signal<ImportNamePreview | null>(null);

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
    libraryId: new FormControl<number | null>(null),
    kind: new FormControl<BookKind | null>(null),
    startYear: new FormControl<string>(''),
    edition: new FormControl<string>(''),
  });

  ngOnInit() {
    this.libraryService.getLibraries().pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(libraries => this.libraries.set(libraries));

    this.organizerService.getDraft(this.item.relativePath).pipe(takeUntilDestroyed(this.destroyRef)).subscribe(draft => {
      const m = draft.metadata;
      this.editForm.patchValue({
        title: m.title ?? '', series: m.series ?? '', volume: m.volume ?? '', number: m.number ?? '',
        writers: (m.writers ?? []).join(', '), translators: (m.translators ?? []).join(', '),
        publisher: m.publisher ?? '', language: m.language ?? '', releaseDate: m.releaseDate ?? '',
        summary: m.summary ?? '', isbn: m.isbn ?? '', genres: (m.genres ?? []).join(', '),
        libraryId: draft.libraryId, kind: draft.kind, startYear: draft.startYear ?? '', edition: draft.edition ?? '',
      });
      this.loading.set(false);
      this.refreshPreview();
    });

    this.editForm.valueChanges.pipe(
      debounceTime(400),
      switchMap(() => this.organizerService.previewName(this.toDraft())),
      takeUntilDestroyed(this.destroyRef)
    ).subscribe(preview => this.preview.set(preview));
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
    this.organizerService.saveDraft(this.toDraft()).subscribe({
      next: () => this.modal.close(true),
      error: err => this.toastr.error(typeof err.error === 'string' ? err.error : 'Could not save')
    });
  }

  private toDraft(): ImportDraft {
    const v = this.editForm.getRawValue();
    const text = (value: string | null) => value && value.trim() !== '' ? value.trim() : null;
    const list = (value: string | null) => value && value.trim() !== ''
      ? value.split(',').map(x => x.trim()).filter(x => x !== '')
      : null;

    return {
      relativePath: this.item.relativePath,
      metadata: {
        title: text(v.title), series: text(v.series), volume: text(v.volume), number: text(v.number),
        writers: list(v.writers), translators: list(v.translators), publisher: text(v.publisher),
        language: text(v.language), releaseDate: text(v.releaseDate), summary: text(v.summary),
        isbn: text(v.isbn), genres: list(v.genres),
      },
      libraryId: v.libraryId === null ? null : Number(v.libraryId),
      kind: v.kind === null || (v.kind as unknown) === '' ? null : Number(v.kind),
      startYear: text(v.startYear),
      edition: text(v.edition),
      saved: true,
    };
  }
}
