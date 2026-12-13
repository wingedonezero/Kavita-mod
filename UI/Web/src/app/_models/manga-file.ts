import {MangaFormat} from './manga-format';

export interface MangaFile {
  id: number;
  filePath: string;
  pages: number;
  format: MangaFormat;
  created: string;
  bytes: number;
  koreaderHash: string;
  // Kavita-mod: file checksums
  contentFingerprint: string | null;
  fileCrc32: string | null;
  fileSha256: string | null;
  checksumsUpdatedUtc: string | null;
}
