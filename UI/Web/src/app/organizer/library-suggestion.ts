import {Library, LibraryType} from '../_models/library/library';

/** The libraries a fresh setup starts with, and the names they get */
export const BASE_LIBRARIES: {type: LibraryType, name: string}[] = [
  {type: LibraryType.Manga, name: 'Manga'},
  {type: LibraryType.Manhwa, name: 'Manhwa'},
  {type: LibraryType.Manhua, name: 'Manhua'},
  {type: LibraryType.ComicVine, name: 'Comics'},
  {type: LibraryType.Book, name: 'Ebooks'},
  {type: LibraryType.LightNovel, name: 'Light Novels'},
];

/** Library types for each kind of series a provider names, best first */
const TYPES_FOR_SERIES: Record<string, LibraryType[]> = {
  'manga': [LibraryType.Manga],
  'manhwa': [LibraryType.Manhwa, LibraryType.Manga],
  'manhua': [LibraryType.Manhua, LibraryType.Manga],
  'oel': [LibraryType.Manga],
  'light-novel': [LibraryType.LightNovel, LibraryType.Book],
  'novel': [LibraryType.Book, LibraryType.LightNovel],
  'comic': [LibraryType.ComicVine, LibraryType.Comic],
};

/**
 * Kavita-mod: the library a series most likely belongs in, by what the provider says it is. Null when that is not
 * known, or when two libraries fit equally well.
 */
export function suggestLibrary(libraries: Library[], seriesType: string | null | undefined): number | null {
  for (const type of TYPES_FOR_SERIES[seriesType ?? ''] ?? []) {
    const fitting = libraries.filter(l => l.type === type);
    if (fitting.length > 0) return fitting.length === 1 ? fitting[0].id : null;
  }
  return null;
}
