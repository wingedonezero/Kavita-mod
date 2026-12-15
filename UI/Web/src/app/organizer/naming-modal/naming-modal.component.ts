import {ChangeDetectionStrategy, Component, computed, DestroyRef, inject, OnInit, signal} from '@angular/core';
import {takeUntilDestroyed} from '@angular/core/rxjs-interop';
import {FormControl, FormGroup, ReactiveFormsModule} from '@angular/forms';
import {NgbActiveModal} from '@ng-bootstrap/ng-bootstrap';
import {translate, TranslocoDirective} from '@jsverse/transloco';
import {ToastrService} from '@openng/ngx-toastr';
import {debounceTime, lastValueFrom, switchMap, tap} from 'rxjs';
import {OrganizerService} from '../../_services/organizer.service';
import {NamingCheck, NamingPatterns, NamingSettings, SeriesRename} from '../../_models/organizer/import';

type PatternKey = keyof NamingPatterns;

/**
 * Kavita-mod: the naming patterns, with examples as they are typed. Saving them renames nothing; books already filed
 * are listed with their old and new names first, and renamed only for the series that are ticked.
 */
@Component({
  selector: 'app-naming-modal',
  templateUrl: './naming-modal.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, TranslocoDirective]
})
export class NamingModalComponent implements OnInit {
  protected readonly modal = inject(NgbActiveModal);
  private readonly organizerService = inject(OrganizerService);
  private readonly toastr = inject(ToastrService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly keys: PatternKey[] = ['seriesFolder', 'volume', 'chapter', 'issue', 'seriesBook', 'singleFolder', 'single'];

  form = new FormGroup({
    seriesFolder: new FormControl('', {nonNullable: true}),
    volume: new FormControl('', {nonNullable: true}),
    chapter: new FormControl('', {nonNullable: true}),
    issue: new FormControl('', {nonNullable: true}),
    seriesBook: new FormControl('', {nonNullable: true}),
    singleFolder: new FormControl('', {nonNullable: true}),
    single: new FormControl('', {nonNullable: true}),
  });
  settings = signal<NamingSettings | null>(null);
  check = signal<NamingCheck | null>(null);
  /** Whether the check is for what is in the boxes now */
  checked = signal(true);
  changed = signal(false);
  saving = signal(false);
  canSave = computed(() => this.changed() && this.checked() && !this.saving() && Object.keys(this.check()?.problems ?? {}).length === 0);

  /** Null until asked for */
  renames = signal<SeriesRename[] | null>(null);
  looking = signal(false);
  /** Series to rename */
  ticked = signal<ReadonlySet<number>>(new Set());
  /** How many of the ticked series are done; null when not renaming */
  done = signal<number | null>(null);
  renameProblems = signal<string[]>([]);

  ngOnInit() {
    this.organizerService.getNaming().pipe(takeUntilDestroyed(this.destroyRef)).subscribe(s => this.show(s));
    this.form.valueChanges.pipe(
      tap(() => {
        this.checked.set(false);
        this.changed.set(this.keys.some(k => this.form.controls[k].value.trim() !== this.settings()?.patterns[k]));
      }),
      debounceTime(250),
      switchMap(() => this.organizerService.checkNaming(this.form.getRawValue())),
      takeUntilDestroyed(this.destroyRef)
    ).subscribe(check => {
      this.check.set(check);
      this.checked.set(true);
    });
  }

  private show(settings: NamingSettings) {
    this.settings.set(settings);
    this.form.reset(settings.patterns, {emitEvent: false});
    this.check.set(settings.check);
    this.checked.set(true);
    this.changed.set(false);
  }

  isDefault(key: PatternKey) {
    return this.form.controls[key].value === this.settings()?.defaults[key];
  }

  reset(key: PatternKey) {
    this.form.controls[key].setValue(this.settings()!.defaults[key]);
  }

  save() {
    this.saving.set(true);
    this.organizerService.saveNaming(this.form.getRawValue()).subscribe({
      next: settings => {
        this.show(settings);
        this.saving.set(false);
        this.renames.set(null); // the list was for the old patterns
        this.toastr.success(translate('naming-modal.saved'));
      },
      error: () => this.saving.set(false)
    });
  }

  look() {
    this.looking.set(true);
    this.organizerService.previewRenames().subscribe({
      next: renames => {
        this.renames.set(renames);
        this.ticked.set(new Set(renames.filter(r => this.changes(r) > 0).map(r => r.seriesId)));
        this.looking.set(false);
      },
      error: () => this.looking.set(false)
    });
  }

  changes(rename: SeriesRename) {
    return rename.files.length + (rename.newFolder === null ? 0 : 1);
  }

  toggle(rename: SeriesRename) {
    const ticked = new Set(this.ticked());
    if (!ticked.delete(rename.seriesId)) ticked.add(rename.seriesId);
    this.ticked.set(ticked);
  }

  /** One series at a time, so a long library shows how far it is and one problem stops nothing else */
  async rename() {
    const series = (this.renames() ?? []).filter(r => this.ticked().has(r.seriesId));
    const problems: string[] = [];
    let renamed = 0;
    this.renameProblems.set([]);
    for (const [i, one] of series.entries()) {
      this.done.set(i);
      try {
        const result = await lastValueFrom(this.organizerService.renameSeries(one.seriesId));
        renamed += result.renamed;
        problems.push(...result.problems.map(p => `${one.seriesName}: ${p}`));
      } catch {
        problems.push(`${one.seriesName}: ${translate('naming-modal.rename-failed')}`);
      }
    }
    this.done.set(null);
    this.renameProblems.set(problems);
    if (renamed > 0) this.toastr.success(translate('naming-modal.renamed', {count: renamed}));
    this.look();
  }
}
