# Kavita-mod: book fields, where they come from, and where they go

The organizer's record keeps every field below for every book, whatever the file can hold. Each file format then
gets the fullest correct version of what it can hold. A field marked "record only" for a format stays in the record
(and the editor) and is never lost.

Audited 14 December 2026 against real answers from each provider (saved in
`Kavita.Services.Tests/Test Data/ProviderSamples`, checked by `ProviderSampleTests`). A new provider gets a column
here and a sample test before it is used.

## Providers → record

| Record field | RanobeDB (light novels, per volume) | AniList (series only) | MangaBaka (series, per-volume works) | Open Library (editions) |
|---|---|---|---|---|
| Title | book title in the chosen language | — | work `sub_title` | edition title + subtitle |
| Series | series title | English title, else romaji | series title | — |
| Volume | place among main books | — | work `sequence_string` (main only) | — |
| Writers | original edition `author` (given name first) | staff "Story", "Story & Art", "Original Story" | `authors` | authors |
| Illustrators | original edition `artist` | — | — | contributors "Illustrator", "Artist" |
| Pencillers | — | staff "Art", "Illustration" | `artists` | — |
| Translators | translated edition `translator` | staff "Translator (English)" | — | contributors "Translator" |
| Letterers | — | staff "Lettering (English)" | — | — |
| Editors | translated edition `editor` | — | — | contributors "Editor" |
| Publisher | release publisher (`publisher`) | English link site (checked by hand) | edition collection publisher | `publishers[0]` |
| Imprint | release publisher (`imprint`), e.g. Yen On | — | — | — |
| OriginalPublisher | book publisher in the original language, e.g. KADOKAWA | — | publishers of type Original | — |
| Language | chosen language when a release exists | chosen language | chosen language | `languages[0]` |
| OriginalLanguage | `olang` | from `countryOfOrigin` | `original_language` | — |
| ReleaseDate | release date (digital first) | — | work `release_date` | `publish_date` |
| OriginalReleaseDate | first release in the original language | — | — | — |
| ReleaseFormat | release `format` (digital/print) | — | edition medium | `physical_format` |
| PageCount | release `pages` | — | work `pages` | `number_of_pages` |
| Isbn | release `isbn13` | — | work identifier `isbn` | `isbn_13`, else `isbn_10` |
| Summary | book description (credit line removed) | description (HTML removed) | work description, else series | edition, else work description |
| Genres | series tags of type genre | `genres` | `genres` | first 5 short subjects |
| Tags | other series tags | tags ranked ≥ 60, no spoilers | defining/core `tags_v2`, no spoilers | further subjects (up to 20) |
| AgeRating | — | from adult flag and genres | from `content_rating` | — |
| Characters | — | main and supporting characters | — | work `subject_people` |
| Locations | — | — | — | work `subject_places` |
| Status, Count | `publication_status`, main book count when finished | `status`, `volumes` when finished | `status`, `final_volume` when finished | — |
| OriginalTitle | `title_orig` (when it differs) | — | — | `translation_of` |
| RomanizedTitle | book `romaji_orig` | — | — | — |
| LocalizedSeries | series `title_orig` | `title.native` | `native_title` | — |
| RomanizedSeries | series `romaji_orig` | `title.romaji` | `romanized_title` | — |
| OtherSeriesNames | other titles in the chosen language, aliases | `synonyms` in Latin letters | `secondary_titles` in the chosen language | — |
| Rating (0–100) | — | `averageScore` | `rating` | — |
| SeriesType | light-novel | from country: manga, manhwa, manhua | `type` | — |
| ReadingDirection | — | JP rtl; KR, CN ltr | edition `reading`, else from type | — |
| Identifiers | ranobedb, ranobedb-series, ranobedb-release, anilist, mal, wikidata | anilist, mal | mangabaka, mangabaka-work, anilist, mal, mangaupdates, kitsu, ann, anime-planet | openlibrary, openlibrary-work, goodreads, librarything, oclc, lccn |
| WebLinks | release publisher page and store page, series website, web novel | site and info links | series page, work and edition publisher links | — |
| Cover (picked separately) | book image | `coverImage` | series cover | edition cover |

Not taken on purpose: prices, trim sizes, popularity history, per-user statistics, anime adaptation details,
staff ids (kept for later, with people's pictures).

## Record → files

"record only" means the format has no correct place for it. Identifiers also become links in ComicInfo's Web.
A sort name left empty is worked out when the file is written ("The Witcher" → "Witcher, The") and read back as empty.

| Record field | EPUB 3 | EPUB 2 | ComicInfo (CBZ) |
|---|---|---|---|
| Title, TitleSort | `dc:title` + `file-as` | `dc:title`, `calibre:title_sort` removed when stale | Title (TitleSort record only) |
| Series, Volume/Number | `belongs-to-collection` + `group-position`, and calibre:series | calibre:series, calibre:series_index | Series, Volume (whole numbers), Number |
| SeriesSort | record only | record only | SeriesSort |
| LocalizedSeries | `alternate-script` on the collection | record only | LocalizedSeries |
| OriginalTitle, OriginalLanguage | `alternate-script` on the title, with its language | record only | record only |
| Writers | `dc:creator` role aut | `dc:creator opf:role="aut"` | Writer |
| Translators, Illustrators, CoverArtists, Editors | `dc:contributor` roles trl, ill, cov, edt | same, with `opf:role` | Translator, Penciller (with Pencillers), CoverArtist, Editor |
| Pencillers, Inkers, Colorists, Letterers | record only | record only | Penciller, Inker, Colorist, Letterer |
| Publisher | `dc:publisher` | `dc:publisher` | Publisher |
| Imprint | record only | record only | Imprint |
| Language | `dc:language` | `dc:language` | LanguageISO |
| ReleaseDate | `dc:date` | `dc:date` | Year, Month, Day |
| Summary | `dc:description` | `dc:description` | Summary |
| Isbn | `dc:identifier` urn:isbn | `dc:identifier opf:scheme="ISBN"` | GTIN (as ISBN-13) |
| Identifiers | `dc:identifier` "source:id" | `dc:identifier opf:scheme` | as links in Web |
| Genres, Tags | `dc:subject` (one list) | `dc:subject` | Genre, Tags |
| WebLinks | record only | record only | Web |
| Characters, Teams, Locations | record only | record only | Characters, Teams, Locations |
| StoryArc, StoryArcNumber | record only | record only | StoryArc, StoryArcNumber |
| AgeRating | record only | record only | AgeRating (ComicInfo's values) |
| Count | record only | record only | Count |
| Rating | record only (calibre's rating scale is unreliable) | record only | CommunityRating (0–5) |
| ReadingDirection, SeriesType | record only | record only | Manga (YesAndRightToLeft, Yes, No) |
| Status, ReleaseFormat, PageCount, OriginalPublisher, OriginalReleaseDate, RomanizedTitle, RomanizedSeries, OtherSeriesNames | record only | record only | record only (ComicInfo's PageCount is the file's own page count, not the printed one) |
