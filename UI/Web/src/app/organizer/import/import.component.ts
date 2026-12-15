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
import {confirmModal, editModal} from '../../_models/modal/modal-options';
import {ManagedFoldersModalComponent} from '../managed-folders-modal/managed-folders-modal.component';
import {NamingModalComponent} from '../naming-modal/naming-modal.component';
import {ConfirmService} from '../../shared/confirm.service';
import {translate} from '@jsverse/transloco';
import {ImportSeriesModalComponent} from '../import-series-modal/import-series-modal.component';

/** Files in Import whose names point to the same series */
export interface ImportGroup {
  key: string;
  name: string;
  items: ImportItem[];
}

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
  private readonly confirmService = inject(ConfirmService);
  applying = signal<string | null>(null);
  private readonly destroyRef = inject(DestroyRef);

  loading = signal(true);
  listing = signal<ImportListing | null>(null);
  items = computed(() => this.listing()?.items ?? []);
  withWarnings = computed(() => this.items().filter(i => i.warnings.length > 0).length);
  withMatches = computed(() => this.items().filter(i => i.matches.length > 0).length);

  /** Paths of the files ticked for matching as one series */
  selected = signal<ReadonlySet<string>>(new Set());
  selectedItems = computed(() => this.items().filter(i => this.selected().has(i.relativePath)));
  /** Series with more than one file in Import, read from the file names */
  groups = computed<ImportGroup[]>(() => {
    const groups = new Map<string, ImportGroup>();
    for (const item of this.items()) {
      if (!item.kavitaCanRead) continue;
      const name = item.nameSeries || item.series;
      if (!name) continue;
      const key = name.toLowerCase().replace(/[^\p{L}\p{N}]+/gu, '');
      const group = groups.get(key) ?? {key, name, items: []};
      group.items.push(item);
      groups.set(key, group);
    }
    return [...groups.values()].filter(g => g.items.length > 1).sort((a, b) => b.items.length - a.items.length);
  });

  ngOnInit() {
    this.load();
  }

  load() {
    this.loading.set(true);
    this.organizerService.getImport().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: listing => {
        this.listing.set(listing);
        const paths = new Set(listing.items.map(i => i.relativePath));
        this.selected.set(new Set([...this.selected()].filter(p => paths.has(p))));
        this.loading.set(false);
      },
      error: () => this.loading.set(false)
    });
  }

  chooseBooksFolder() {
    const modalRef = this.modalService.open(DirectoryPickerModalComponent);
    modalRef.setInput('startingFolder', this.listing()?.booksFolder || '');
    modalRef.setInput('helpUrl', '');
    modalRef.closed.subscribe(async (result: DirectoryPickerResult) => {
      if (!result.success || result.folderPath === '') return;
      if (!await this.confirmService.confirm(translate('import-page.confirm-books-folder', {folder: result.folderPath}))) return;
      this.organizerService.setBooksFolder(result.folderPath).subscribe({
        next: () => this.load(),
        error: err => this.toastr.error(typeof err.error === 'string' ? err.error : 'Could not set the Books folder')
      });
    });
  }

  openManagedFolders() {
    this.modalService.open(ManagedFoldersModalComponent, confirmModal());
  }

  openNaming() {
    this.modalService.open(NamingModalComponent, editModal());
  }

  edit(item: ImportItem) {
    const ref = this.modalService.open(ImportEditModalComponent, editModal());
    ref.componentInstance.item = item;
    ref.closed.subscribe((saved: boolean) => {
      if (saved) this.load();
    });
  }

  apply(item: ImportItem, confirmed = false) {
    this.applying.set(item.relativePath);
    this.organizerService.apply(item.relativePath, confirmed).subscribe({
      next: async result => {
        this.applying.set(null);
        if (result.needsConfirmation) {
          const go = await this.confirmService.confirm(
            translate('import-page.confirm-apply', {warnings: result.warnings.join('. ')}));
          if (go) this.apply(item, true);
          return;
        }
        this.toastr.success(translate('import-page.applied', {path: result.targetPath}));
        result.warnings.forEach(w => this.toastr.info(w));
        this.load();
      },
      error: err => {
        this.applying.set(null);
        this.toastr.error(err.error?.error ?? translate('import-page.apply-failed'));
      }
    });
  }

  /** A book that has come back with its details on record can be filed again straight away */
  canApply(item: ImportItem) {
    return item.hasDraft || (item.known?.source === 'record' && !item.known.stillInLibrary);
  }

  knownLabel(item: ImportItem) {
    const k = item.known!;
    const parts = [k.series, k.volume ? 'Vol. ' + k.volume : null, k.number ? '#' + k.number : null].filter(x => !!x);
    return parts.join(' ');
  }

  isSelected(item: ImportItem) {
    return this.selected().has(item.relativePath);
  }

  toggle(item: ImportItem) {
    const next = new Set(this.selected());
    if (next.has(item.relativePath)) next.delete(item.relativePath); else next.add(item.relativePath);
    this.selected.set(next);
  }

  selectGroup(group: ImportGroup) {
    this.selected.set(new Set(group.items.map(i => i.relativePath)));
  }

  clearSelection() {
    this.selected.set(new Set());
  }

  /** Opens the series match window for the ticked files, or for one group */
  matchAsSeries(group?: ImportGroup) {
    const items = group ? group.items : this.selectedItems();
    if (items.length === 0) return;

    const ref = this.modalService.open(ImportSeriesModalComponent, {size: 'xl', scrollable: true});
    ref.componentInstance.items = items;
    ref.componentInstance.seriesName = group?.name ?? (items[0].nameSeries || items[0].series || '');
    ref.closed.subscribe((changed: boolean) => {
      if (!changed) return;
      this.clearSelection();
      this.load();
    });
    ref.dismissed.subscribe(() => this.load());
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
