// Kavita-mod: library organizer

export interface OrganizerSettings {
  booksFolder: string | null;
  importFolder: string | null;
}

export interface ImportLibraryMatch {
  /** identical-file, same-content or series-name */
  kind: 'identical-file' | 'same-content' | 'series-name';
  seriesId: number;
  seriesName: string;
  libraryId: number;
  libraryName: string;
  filePath: string | null;
}

export interface ImportItem {
  relativePath: string;
  fileName: string;
  bytes: number;
  extension: string;
  format: 'epub' | 'archive' | 'pdf' | 'image' | 'unsupported';
  kavitaCanRead: boolean;
  hasMetadata: boolean;
  pages: number;
  series: string | null;
  title: string | null;
  volume: string | null;
  number: string | null;
  isSpecial: boolean;
  writers: string | null;
  publisher: string | null;
  year: number | null;
  language: string | null;
  isbn: string | null;
  fileCrc32: string | null;
  contentFingerprint: string | null;
  hasDraft: boolean;
  matches: ImportLibraryMatch[];
  warnings: string[];
}

export interface ImportListing {
  booksFolder: string | null;
  importFolder: string | null;
  error: string | null;
  items: ImportItem[];
}

/** Kavita-mod: how a book is numbered, which decides its naming pattern (matches the server's BookKind) */
export enum BookKind {
  Volume = 0,
  Chapter = 1,
  Issue = 2,
  Single = 3,
  SeriesBook = 4,
}

export interface BookMetadata {
  title: string | null;
  series: string | null;
  volume: string | null;
  number: string | null;
  writers: string[] | null;
  translators: string[] | null;
  publisher: string | null;
  language: string | null;
  releaseDate: string | null;
  summary: string | null;
  isbn: string | null;
  genres: string[] | null;
}

export interface ImportDraft {
  relativePath: string;
  metadata: BookMetadata;
  libraryId: number | null;
  kind: BookKind | null;
  startYear: string | null;
  edition: string | null;
  saved: boolean;
}

export interface ImportNamePreview {
  libraryFolder: string | null;
  folder: string | null;
  fileName: string | null;
  targetPath: string | null;
  targetExists: boolean;
  error: string | null;
}

export interface ImportApplyResult {
  success: boolean;
  error: string | null;
  needsConfirmation: boolean;
  warnings: string[];
  targetPath: string | null;
  fileCrc32: string | null;
  metadataWritten: boolean;
  packagingFixed: boolean;
}
