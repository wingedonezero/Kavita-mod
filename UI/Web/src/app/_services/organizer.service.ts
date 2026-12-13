import {HttpClient} from '@angular/common/http';
import {inject, Injectable} from '@angular/core';
import {environment} from '../../environments/environment';
import {ImportListing, OrganizerSettings} from '../_models/organizer/import';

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
}
