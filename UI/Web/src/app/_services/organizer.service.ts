import {HttpClient} from '@angular/common/http';
import {inject, Injectable} from '@angular/core';
import {environment} from '../../environments/environment';
import {ImportApplyResult, ImportDraft, ImportListing, ImportNamePreview, OrganizerSettings} from '../_models/organizer/import';

/**
 * Kavita-mod: library organizer (admin only)
 */
@Injectable({
  providedIn: 'root'
})
export class OrganizerService {
  private http = inject(HttpClient);
  baseUrl = environment.apiUrl;

  getSettings() {
    return this.http.get<OrganizerSettings>(this.baseUrl + 'organizer/settings');
  }

  setBooksFolder(booksFolder: string) {
    return this.http.post<OrganizerSettings>(this.baseUrl + 'organizer/settings', {booksFolder});
  }

  getImport() {
    return this.http.get<ImportListing>(this.baseUrl + 'organizer/import');
  }

  getDraft(relativePath: string) {
    return this.http.get<ImportDraft>(this.baseUrl + 'organizer/import/draft', {params: {path: relativePath}});
  }

  saveDraft(draft: ImportDraft) {
    return this.http.post<ImportDraft>(this.baseUrl + 'organizer/import/draft', draft);
  }

  previewName(draft: ImportDraft) {
    return this.http.post<ImportNamePreview>(this.baseUrl + 'organizer/import/preview-name', draft);
  }

  apply(relativePath: string, confirmed = false) {
    return this.http.post<ImportApplyResult>(this.baseUrl + 'organizer/import/apply', {relativePath, confirmed});
  }
}
