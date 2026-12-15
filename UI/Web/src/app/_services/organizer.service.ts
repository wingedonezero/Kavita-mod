import {HttpClient} from '@angular/common/http';
import {inject, Injectable} from '@angular/core';
import {environment} from '../../environments/environment';
import {
  BookRefresh, ImportApplyBatchItem, ImportApplyResult, ImportDraft, ImportListing, LibraryBook, LibrarySeries, ImportNamePreview, MetadataCandidate, MetadataMatch,
  LibraryMove, ManagedFolders, NamingCheck, NamingPatterns, NamingSettings, NewLibraryFolder, SeriesRename,
  SeriesRenameResult, MetadataProvider, MetadataSeries, OrganizerSettings
} from '../_models/organizer/import';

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

  getManagedFolders() {
    return this.http.get<ManagedFolders>(this.baseUrl + 'organizer/managed-folders');
  }

  /** Null when no Books folder is set */
  getLibraryFolder(name: string) {
    return this.http.get<NewLibraryFolder | null>(this.baseUrl + 'organizer/library-folder', {params: {name}});
  }

  getNaming() {
    return this.http.get<NamingSettings>(this.baseUrl + 'organizer/naming');
  }

  checkNaming(patterns: NamingPatterns) {
    return this.http.post<NamingCheck>(this.baseUrl + 'organizer/naming/check', patterns);
  }

  saveNaming(patterns: NamingPatterns) {
    return this.http.post<NamingSettings>(this.baseUrl + 'organizer/naming', patterns);
  }

  previewRenames() {
    return this.http.get<SeriesRename[]>(this.baseUrl + 'organizer/naming/renames');
  }

  renameSeries(seriesId: number) {
    return this.http.post<SeriesRenameResult>(this.baseUrl + 'organizer/naming/rename-series', {}, {params: {seriesId}});
  }

  previewMoveSeries(seriesId: number, libraryId: number) {
    return this.http.get<LibraryMove>(this.baseUrl + 'organizer/move-series', {params: {seriesId, libraryId}});
  }

  moveSeries(seriesId: number, libraryId: number) {
    return this.http.post<LibraryMove>(this.baseUrl + 'organizer/move-series', {}, {params: {seriesId, libraryId}});
  }

  setDeleteList(entries: string[]) {
    return this.http.post<ManagedFolders>(this.baseUrl + 'organizer/managed-folders/delete-list', entries);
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
    if (draft.fileId) return this.http.post<ImportNamePreview>(this.baseUrl + 'organizer/library-book/preview-name', draft);
    return this.http.post<ImportNamePreview>(this.baseUrl + 'organizer/import/preview-name', draft);
  }

  /** A book already in a library, with its details */
  getLibraryBook(fileId: number) {
    return this.http.get<LibraryBook>(this.baseUrl + 'organizer/library-book', {params: {fileId}});
  }

  /** What asking a book's provider again, by its saved id, would change; nothing is written */
  previewRefresh(fileId: number, replace: boolean) {
    return this.http.get<BookRefresh>(this.baseUrl + 'organizer/library-book/refresh', {params: {fileId, replace}});
  }

  /** A series already in a library, with its books */
  getLibrarySeries(seriesId: number) {
    return this.http.get<LibrarySeries>(this.baseUrl + 'organizer/library-series', {params: {seriesId}});
  }

  /** Writes several library books' details into their files, each on its own, then rescans once */
  saveLibraryBooks(drafts: ImportDraft[]) {
    return this.http.post<ImportApplyBatchItem[]>(this.baseUrl + 'organizer/library-series/save', drafts);
  }

  /** Writes a library book's details into its file and record, renaming it if its name changes */
  saveLibraryBook(draft: ImportDraft) {
    return this.http.post<ImportApplyResult>(this.baseUrl + 'organizer/library-book', draft);
  }

  apply(relativePath: string, confirmed = false) {
    return this.http.post<ImportApplyResult>(this.baseUrl + 'organizer/import/apply', {relativePath, confirmed});
  }

  applyBatch(relativePaths: string[], confirmed = false) {
    return this.http.post<ImportApplyBatchItem[]>(this.baseUrl + 'organizer/import/apply-batch', {relativePaths, confirmed});
  }

  searchSeries(provider: string, query: string, language = 'en') {
    return this.http.post<MetadataSeries[]>(this.baseUrl + 'organizer/search-series', {provider, query, language});
  }

  getSeries(provider: string, providerId: string, language = 'en') {
    return this.http.post<MetadataSeries>(this.baseUrl + 'organizer/series', {provider, providerId, language});
  }

  getProviders() {
    return this.http.get<MetadataProvider[]>(this.baseUrl + 'organizer/providers');
  }

  search(provider: string, query: string | null, isbn: string | null, language = 'en') {
    return this.http.post<MetadataCandidate[]>(this.baseUrl + 'organizer/search', {provider, query, isbn, language});
  }

  matchDetails(candidate: MetadataCandidate, language = 'en') {
    return this.http.post<MetadataMatch>(this.baseUrl + 'organizer/match-details',
      {provider: candidate.provider, providerId: candidate.providerId, releaseId: candidate.releaseId, language});
  }
}
