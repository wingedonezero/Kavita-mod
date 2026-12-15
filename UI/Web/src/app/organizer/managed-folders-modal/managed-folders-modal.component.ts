import {ChangeDetectionStrategy, Component, DestroyRef, inject, OnInit, signal} from '@angular/core';
import {takeUntilDestroyed} from '@angular/core/rxjs-interop';
import {DatePipe} from '@angular/common';
import {FormControl, ReactiveFormsModule} from '@angular/forms';
import {NgbActiveModal} from '@ng-bootstrap/ng-bootstrap';
import {translate, TranslocoDirective} from '@jsverse/transloco';
import {ToastrService} from '@openng/ngx-toastr';
import {OrganizerService} from '../../_services/organizer.service';
import {ManagedFolders} from '../../_models/organizer/import';
import {UtcToLocalDatePipe} from '../../_pipes/utc-to-locale-date.pipe';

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

  folders = signal<ManagedFolders | null>(null);
  /** One entry per line */
  deleteList = new FormControl('', {nonNullable: true});

  ngOnInit() {
    this.organizerService.getManagedFolders().pipe(takeUntilDestroyed(this.destroyRef)).subscribe(f => this.show(f));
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
