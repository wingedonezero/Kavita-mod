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
  matches: ImportLibraryMatch[];
  warnings: string[];
}

export interface ImportListing {
  booksFolder: string | null;
  importFolder: string | null;
  error: string | null;
  items: ImportItem[];
}
