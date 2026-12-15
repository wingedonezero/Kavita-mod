import {ChangeDetectionStrategy, Component, computed, DestroyRef, inject, OnInit, signal} from '@angular/core';
import {takeUntilDestroyed} from '@angular/core/rxjs-interop';
import {DatePipe} from '@angular/common';
import {FormControl, ReactiveFormsModule} from '@angular/forms';
import {NgbActiveModal} from '@ng-bootstrap/ng-bootstrap';
import {translate, TranslocoDirective} from '@jsverse/transloco';
import {ToastrService} from '@openng/ngx-toastr';
import {OrganizerService} from '../../_services/organizer.service';
import {ManagedFolders} from '../../_models/organizer/import';
import {UtcToLocalDatePipe} from '../../_pipes/utc-to-locale-date.pipe';
import {LibraryService} from '../../_services/library.service';
import {ModalService} from '../../_services/modal.service';
import {editModal} from '../../_models/modal/modal-options';
import {Library, LibraryType} from '../../_models/library/library';
import {LibrarySettingsModalComponent} from '../../sidenav/_modals/library-settings-modal/library-settings-modal.component';
import {BASE_LIBRARIES} from '../library-suggestion';

/**
 * Kavita-mod: which libraries are managed, the files deleted on sight, and what was moved or deleted lately
 */
@Component({
  selector: 'app-managed-folders-modal',
  templateUrl: './managed-folders-modal.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, TranslocoDirective, DatePipe, UtcToLocalDatePipe]
})
export class ManagedFoldersModalComponent implements OnInit {
  protected readonly modal = inject(NgbActiveModal);
  private readonly organizerService = inject(OrganizerService);
  private readonly toastr = inject(ToastrService);
  private readonly destroyRef = inject(DestroyRef);

  private readonly libraryService = inject(LibraryService);
  private readonly modalService = inject(ModalService);

  folders = signal<ManagedFolders | null>(null);
  libraries = signal<Library[] | null>(null);
  /** The usual libraries there is none of yet; either comic type will do for comics */
  missing = computed(() => {
    const have = this.libraries()?.map(l => l.type);
    if (!have) return [];
    return BASE_LIBRARIES.filter(b => !have.includes(b.type) && !(b.type === LibraryType.ComicVine && have.includes(LibraryType.Comic)));
  });
  /** One entry per line */
  deleteList = new FormControl('', {nonNullable: true});

  ngOnInit() {
    this.organizerService.getManagedFolders().pipe(takeUntilDestroyed(this.destroyRef)).subscribe(f => this.show(f));
    this.loadLibraries();
  }

  private loadLibraries() {
    this.libraryService.getLibraries().pipe(takeUntilDestroyed(this.destroyRef)).subscribe(l => this.libraries.set(l));
  }

  /** Opens Kavita's own window for a new library, filled in */
  add(type: LibraryType) {
    const ref = this.modalService.open(LibrarySettingsModalComponent, editModal());
    // Kavita 0.9.2's library window takes signal inputs; with no library given it opens as a new one
    ref.setInput('presetType', type);
    ref.closed.subscribe(() => {
      this.loadLibraries();
      this.organizerService.getManagedFolders().subscribe(f => this.folders.set(f));
    });
  }

  save() {
    // A refused entry is shown by Kavita's own error message
    this.organizerService.setDeleteList(this.deleteList.value.split('\n')).subscribe(f => {
      this.show(f);
      this.toastr.success(translate('managed-folders-modal.saved'));
    });
  }

  private show(folders: ManagedFolders) {
    this.folders.set(folders);
    this.deleteList.reset(folders.deleteList.join('\n'));
  }
}
