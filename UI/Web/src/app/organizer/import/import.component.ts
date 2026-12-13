import {ChangeDetectionStrategy, Component, computed, DestroyRef, inject, OnInit, signal} from '@angular/core';
import {takeUntilDestroyed} from '@angular/core/rxjs-interop';
import {RouterLink} from '@angular/router';
import {TranslocoDirective} from '@jsverse/transloco';
import {NgxDatatableModule} from '@siemens/ngx-datatable';
import {ToastrService} from '@openng/ngx-toastr';
import {OrganizerService} from '../../_services/organizer.service';
import {ImportItem, ImportListing} from '../../_models/organizer/import';
import {ModalService} from '../../_services/modal.service';
import {
  DirectoryPickerModalComponent,
  DirectoryPickerResult
} from '../../admin/_modals/directory-picker/directory-picker-modal.component';
import {SideNavCompanionBarComponent} from '../../sidenav/_components/side-nav-companion-bar/side-nav-companion-bar.component';
import {ResponsiveTableComponent} from '../../shared/_components/responsive-table/responsive-table.component';
import {LoadingComponent} from '../../shared/loading/loading.component';
import {BytesPipe} from '../../_pipes/bytes.pipe';
import {ImportEditModalComponent} from '../import-edit-modal/import-edit-modal.component';
import {editModal} from '../../_models/modal/modal-options';

/**
 * Kavita-mod: the Import tab. Lists what is waiting in the Import folder and what Kavita makes of it. Read-only.
 */
@Component({
  selector: 'app-import',
  templateUrl: './import.component.html',
  styleUrls: ['./import.component.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [TranslocoDirective, NgxDatatableModule, RouterLink, SideNavCompanionBarComponent, ResponsiveTableComponent,
    LoadingComponent, BytesPipe]
})
export class ImportComponent implements OnInit {
  private readonly organizerService = inject(OrganizerService);
  private readonly modalService = inject(ModalService);
  private readonly toastr = inject(ToastrService);
  private readonly destroyRef = inject(DestroyRef);

  loading = signal(true);
  listing = signal<ImportListing | null>(null);
  items = computed(() => this.listing()?.items ?? []);
  withWarnings = computed(() => this.items().filter(i => i.warnings.length > 0).length);
  withMatches = computed(() => this.items().filter(i => i.matches.length > 0).length);

  ngOnInit() {
    this.load();
  }

  load() {
    this.loading.set(true);
    this.organizerService.getImport().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: listing => {
        this.listing.set(listing);
        this.loading.set(false);
      },
      error: () => this.loading.set(false)
    });
  }

  chooseBooksFolder() {
    const modalRef = this.modalService.open(DirectoryPickerModalComponent);
    modalRef.setInput('startingFolder', this.listing()?.booksFolder || '');
    modalRef.setInput('helpUrl', '');
    modalRef.closed.subscribe((result: DirectoryPickerResult) => {
      if (!result.success || result.folderPath === '') return;
      this.organizerService.setBooksFolder(result.folderPath).subscribe({
        next: () => this.load(),
        error: err => this.toastr.error(typeof err.error === 'string' ? err.error : 'Could not set the Books folder')
      });
    });
  }

  edit(item: ImportItem) {
    const ref = this.modalService.open(ImportEditModalComponent, editModal());
    ref.componentInstance.item = item;
    ref.closed.subscribe((saved: boolean) => {
      if (saved) this.load();
    });
  }

  trackBy(_: number, item: ImportItem) {
    return item.relativePath;
  }

  numberLabel(item: ImportItem) {
    const parts = [];
    if (item.volume) parts.push('Vol. ' + item.volume);
    if (item.number) parts.push('#' + item.number);
    return parts.join(' ');
  }
}
