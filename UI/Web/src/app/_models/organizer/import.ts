// Kavita-mod: library organizer

export interface OrganizerSettings {
  booksFolder: string | null;
  importFolder: string | null;
}

/** One thing the organizer did to a library folder by itself */
export interface OrganizerLogEntry {
  atUtc: string;
  libraryName: string;
  action: 'moved' | 'deleted';
  reason: 'unknown-book' | 'unknown-file' | 'junk' | 'empty-file' | 'your-list' | 'empty-folder';
  path: string;
  newPath: string | null;
}

/** The folder a new library gets inside the Books folder */
export interface NewLibraryFolder {
  path: string;
  hasFiles: boolean;
  problem: string | null;
}

/** One naming pattern per kind of book, and for the two kinds of folder */
export interface NamingPatterns {
  seriesFolder: string;
  volume: string;
  chapter: string;
  issue: string;
  seriesBook: string;
  singleFolder: string;
  single: string;
}

export interface NamingCheck {
  /** By pattern; only those with problems */
  problems: Partial<Record<keyof NamingPatterns, string[]>>;
  /** By pattern; only those without */
  examples: Partial<Record<keyof NamingPatterns, string[]>>;
}

export interface NamingSettings {
  patterns: NamingPatterns;
  defaults: NamingPatterns;
  tokens: string[];
  check: NamingCheck;
}

/** What following the patterns would change for a series already in a library */
export interface SeriesRename {
  seriesId: number;
  seriesName: string;
  libraryName: string;
  folder: string;
  newFolder: string | null;
  files: {fileId: number, name: string, newName: string}[];
  problems: string[];
}

export interface SeriesRenameResult {
  renamed: number;
  problems: string[];
}

/** What moving a series to another library would do, or did */
export interface LibraryMove {
  problem: string | null;
  newFolder: string | null;
  books: number;
  loseAccess: string[];
}

export interface ManagedFolders {
  managed: string[];
  notManaged: string[];
  deleteList: string[];
  log: OrganizerLogEntry[];
}

export interface ImportLibraryMatch {
  /** identical-file, same-content or series-name */
  kind: 'identical-file' | 'same-content' | 'series-name';
  seriesId: number;
  seriesName: string;
  libraryId: number;
  libraryName: string;
  filePath: string | null;
  /** The library's file is no longer on disk: the book left and has come back */
  fileMissing: boolean;
}

/** A book recognised in Import by its content fingerprint */
export interface KnownBook {
  source: 'record' | 'library';
  series: string | null;
  volume: string | null;
  number: string | null;
  libraryId: number | null;
  libraryName: string | null;
  formerPath: string | null;
  /** That file is still there: this is a second copy, not the book coming back */
  stillInLibrary: boolean;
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
  /** Series and volume read from the file name alone */
  nameSeries: string | null;
  nameVolume: string | null;
  fileCrc32: string | null;
  contentFingerprint: string | null;
  hasDraft: boolean;
  known: KnownBook | null;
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
  // Kept in the organizer's record in full; each file format holds what it can of them
  titleSort?: string | null;
  originalTitle?: string | null;
  originalLanguage?: string | null;
  seriesSort?: string | null;
  localizedSeries?: string | null;
  count?: number | null;
  status?: string | null;
  storyArc?: string | null;
  storyArcNumber?: string | null;
  illustrators?: string[] | null;
  coverArtists?: string[] | null;
  pencillers?: string[] | null;
  inkers?: string[] | null;
  colorists?: string[] | null;
  letterers?: string[] | null;
  editors?: string[] | null;
  imprint?: string | null;
  tags?: string[] | null;
  ageRating?: string | null;
  characters?: string[] | null;
  teams?: string[] | null;
  locations?: string[] | null;
  webLinks?: string[] | null;
  releaseFormat?: string | null;
  identifiers?: Record<string, string> | null;
  // Added 14 December
  romanizedTitle?: string | null;
  romanizedSeries?: string | null;
  otherSeriesNames?: string[] | null;
  originalPublisher?: string | null;
  originalReleaseDate?: string | null;
  pageCount?: number | null;
  rating?: number | null;
  readingDirection?: string | null;
  seriesType?: string | null;
}

export interface ImportDraft {
  relativePath: string;
  metadata: BookMetadata;
  libraryId: number | null;
  kind: BookKind | null;
  startYear: string | null;
  edition: string | null;
  providerIds: Record<string, string>;
  /** Where each field's value came from, by field name (e.g. "title" → "ranobedb", "series" → "manual") */
  sources?: Record<string, string>;
  saved: boolean;
  /** From the organizer's record of a book that has come back: it can be applied as it is */
  fromRecord?: boolean;
  /** Set for a book already in a library: its file id */
  fileId?: number | null;
  /** What the file holds now, and which fields its format can hold (not saved with the draft) */
  file?: FileDetails | null;
}

/** The details inside a book file, and the fields its format can hold */
export interface FileDetails {
  format: string;
  current: BookMetadata | null;
  holds: string[];
  note: string | null;
}

/** A book already in a library, opened in the organizer's editor */
export interface LibraryBook {
  draft: ImportDraft;
  filePath: string;
  seriesId: number;
  seriesName: string;
  libraryId: number;
  libraryName: string;
  chapterId: number;
  volumeId: number;
  bytes: number;
  fileCrc32: string | null;
  contentFingerprint: string | null;
  hasRecord: boolean;
  canHoldMetadata: boolean;
  format: string;
  kavitaVolume: string | null;
  kavitaNumber: string | null;
}

/** What asking a book's provider again would change */
export interface BookRefresh {
  fileId: number;
  relativePath: string;
  provider: string | null;
  providerId: string | null;
  changes: {field: string, now: string, incoming: string}[];
  draft: ImportDraft | null;
  error: string | null;
}

/** A series already in a library, with its books */
export interface LibrarySeries {
  seriesId: number;
  seriesName: string;
  libraryId: number;
  libraryName: string;
  books: LibraryBook[];
  missing: string[];
}

export interface ImportNamePreview {
  libraryFolder: string | null;
  folder: string | null;
  fileName: string | null;
  targetPath: string | null;
  targetExists: boolean;
  existingSeriesFolder: boolean;
  /** What each sorts by when no sort name is typed */
  seriesSort: string | null;
  titleSort: string | null;
  error: string | null;
}

export interface ImportApplyResult {
  success: boolean;
  error: string | null;
  needsConfirmation: boolean;
  warnings: string[];
  targetPath: string | null;
  libraryId: number | null;
  fileCrc32: string | null;
  metadataWritten: boolean;
  packagingFixed: boolean;
}

export interface MetadataProvider {
  id: string;
  name: string;
  description: string;
  supportsIsbn: boolean;
  supportsSeries: boolean;
}

export interface MetadataCandidate {
  provider: string;
  providerId: string;
  title: string;
  series: string | null;
  volume: string | null;
  authors: string | null;
  year: number | null;
  coverUrl: string | null;
  note: string | null;
  releaseId: string | null;
  /** A side book of a series, with no volume number of its own */
  isExtra: boolean;
  /** Release date in the language asked for, when it has one */
  releaseDate: string | null;
  /** True when the book has a release in the language asked for (possibly still to come) */
  inLanguage: boolean;
  /** A whole series whose volumes can be listed and one picked */
  hasVolumes?: boolean;
}

export interface MetadataSeries {
  provider: string;
  providerId: string;
  title: string;
  authors: string | null;
  startYear: number | null;
  coverUrl: string | null;
  providerUrl: string | null;
  bookCount: number;
  originalLanguage: string | null;
  originalTitleLatin: string | null;
  seriesType: string | null;
  /** e.g. "Manhwa · Completed · 9 volumes" */
  note: string | null;
  /** True when the provider lists each volume (RanobeDB); false when it knows only the series (AniList) */
  perVolume: boolean;
  /** Empty in search results; filled when one series is read */
  books: MetadataCandidate[];
}

export interface ImportApplyBatchItem {
  relativePath: string;
  result: ImportApplyResult;
}

export interface MetadataMatch {
  provider: string;
  providerId: string;
  providerUrl: string | null;
  coverUrl: string | null;
  metadata: BookMetadata;
  startYear: string | null;
  notes: string[];
}
