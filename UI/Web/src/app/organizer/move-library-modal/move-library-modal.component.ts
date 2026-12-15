import {ChangeDetectionStrategy, Component, computed, DestroyRef, inject, Input, OnInit, signal} from '@angular/core';
import {takeUntilDestroyed} from '@angular/core/rxjs-interop';
import {FormControl, ReactiveFormsModule} from '@angular/forms';
import {NgbActiveModal} from '@ng-bootstrap/ng-bootstrap';
import {translate, TranslocoDirective} from '@jsverse/transloco';
import {ToastrService} from '@openng/ngx-toastr';
import {filter, finalize, switchMap, tap} from 'rxjs';
import {OrganizerService} from '../../_services/organizer.service';
import {LibraryService} from '../../_services/library.service';
import {LibraryMove} from '../../_models/organizer/import';
import {Library} from '../../_models/library/library';
import {Series} from '../../_models/series';

/**
 * Kavita-mod: moves a series to another library as the same series. Closes with the new library's id once it has moved.
 */
@Component({
  selector: 'app-move-library-modal',
  templateUrl: './move-library-modal.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, TranslocoDirective]
})
export class MoveLibraryModalComponent implements OnInit {
  protected readonly modal = inject(NgbActiveModal);
  private readonly organizerService = inject(OrganizerService);
  private readonly libraryService = inject(LibraryService);
  private readonly toastr = inject(ToastrService);
  private readonly destroyRef = inject(DestroyRef);

  @Input({required: true}) series!: Series;

  libraries = signal<Library[]>([]);
  library = new FormControl<number | null>(null);
  /** The check for the chosen library; null until it is in */
  check = signal<LibraryMove | null>(null);
  moving = signal(false);
  canMove = computed(() => this.check() !== null && !this.check()!.problem && !this.moving());

  ngOnInit() {
    this.libraryService.getLibraries().pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(all => this.libraries.set(all.filter(l => l.id !== this.series.libraryId)));
    this.library.valueChanges.pipe(
      tap(() => this.check.set(null)),
      filter(id => id !== null),
      switchMap(id => this.organizerService.previewMoveSeries(this.series.id, id)),
      takeUntilDestroyed(this.destroyRef)
    ).subscribe(check => this.check.set(check));
  }

  move() {
    const libraryId = this.library.value;
    if (libraryId === null || !this.canMove()) return;

    this.moving.set(true);
    this.library.disable({emitEvent: false});
    this.organizerService.moveSeries(this.series.id, libraryId).pipe(finalize(() => {
      this.moving.set(false);
      this.library.enable({emitEvent: false});
    })).subscribe(result => {
      if (result.problem) {
        this.check.set(result);
        return;
      }
      this.toastr.success(translate('move-library-modal.moved',
        {series: this.series.name, library: this.libraries().find(l => l.id === libraryId)?.name}));
      this.modal.close(libraryId);
    });
  }
}
