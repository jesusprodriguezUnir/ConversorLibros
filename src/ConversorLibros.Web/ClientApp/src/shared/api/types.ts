export interface WebSettings {
  piperModelDir: string;
  outputRoot: string;
  ollamaUrl: string;
  ollamaModel: string;
  ffmpegOverride: string;
  calibreOverride: string;
  defaultSpeed: number;
  defaultFormat: "opus" | "m4b";
  booksRoot?: string;
  deleteChapterWavsAfterExport: boolean;
  deleteChunkCacheAfterExport: boolean;
}

export interface PiperValidationStatus {
  isValid: boolean;
  message: string;
}

export interface FfmpegStatus {
  found: boolean;
  resolvedPath: string | null;
  message: string;
}

export interface CalibreStatus {
  found: boolean;
  /** Folder that contains the Calibre command-line tools. */
  resolvedPath: string | null;
  message: string;
}

interface KindleSettingsFields {
  kindleAddress: string;
  senderAddress: string;
  smtpHost: string;
  smtpPort: number;
  security: "starttls" | "ssl";
  userName: string;
}

export interface KindleSettingsRequest extends KindleSettingsFields {
  /** Empty keeps the stored password. */
  password: string;
}

export interface KindleSettingsResponse extends KindleSettingsFields {
  hasPassword: boolean;
  isConfigured: boolean;
}

export interface KindleTestResponse {
  connected: boolean;
  message: string;
}

export interface KindleDeliveryRequest {
  bookIds?: string[];
  all?: boolean;
  resend?: boolean;
  /** Counts the books without queuing them. */
  dryRun?: boolean;
}

export interface KindleEnqueueResponse {
  queued: number;
  alreadySent: number;
  alreadyQueued: number;
  noEpub: number;
}

export interface KindleDeliveryDto {
  id: string;
  bookId: string;
  title: string;
  status: "queued" | "sending" | "sent" | "failed" | "too_large" | "cancelled";
  error: string | null;
  createdAt: string;
  finishedAt: string | null;
}

export interface KindleQueueDto {
  state: "idle" | "sending" | "paused";
  pauseReason: string | null;
  /** Oldest first. */
  deliveries: KindleDeliveryDto[];
}

export interface SettingsResponse {
  settings: WebSettings;
  piper: PiperValidationStatus;
  ffmpeg: FfmpegStatus;
  effectivePiperModelDir: string;
  piperAutoDetected: boolean;
  calibre: CalibreStatus;
}

export interface TestOllamaResponse {
  connected: boolean;
  modelInstalled: boolean;
  models: string[];
  message: string;
}

export interface DirectoryEntryDto {
  name: string;
  path: string;
}

export interface FileSystemBrowseResponse {
  currentPath: string | null;
  parentPath: string | null;
  directories: DirectoryEntryDto[];
}

export interface LibraryItemDto {
  id: string;
  title: string;
  author: string;
  format: "opus" | "m4b";
  chapterCount: number;
  durationSeconds: number | null;
  hasCover: boolean;
  coverUrl: string | null;
  hasReader: boolean;
}

export interface ReaderIndexChapterDto {
  index: number;
  title: string;
  durationMs: number;
  audioKind: string | null;
}

export interface ReaderIndexDto {
  available: boolean;
  reason: "no-data" | "unreadable" | null;
  title: string | null;
  hasCover: boolean;
  chapters: ReaderIndexChapterDto[];
  hasAudio?: boolean;
}

export interface FacetItemDto {
  name: string;
  count: number;
}

export interface LibraryCountsDto {
  all: number;
  withAudio: number;
  textOnly: number;
  converting: number;
}

export interface LibraryFacetsDto {
  counts: LibraryCountsDto;
  authors: FacetItemDto[];
  series: FacetItemDto[];
  tags: FacetItemDto[];
}

export interface CatalogBookDto {
  id: string;
  title: string;
  author: string;
  series: string | null;
  seriesIndex: number | null;
  publisher: string | null;
  publishedDate: string | null;
  isbn: string | null;
  description: string | null;
  language: string | null;
  tags: string[];
  epubPath: string | null;
  hasEpub: boolean;
  hasCover: boolean;
  coverUrl: string | null;
  hasReader: boolean;
  audioStatus: "none" | "queued" | "converting" | "ready" | "error";
  audioFormat: "opus" | "m4b" | null;
  audioDurationSeconds: number | null;
  chapterCount: number;
  readingChapter: number | null;
  readingPercent: number;
  lastReadAt: string | null;
  isLegacy: boolean;
  createdAt: string;
}

export interface LibraryCatalogResponse {
  items: CatalogBookDto[];
  totalCount: number;
  facets: LibraryFacetsDto;
  booksRoot: string;
  outputRoot: string;
}

export interface FolderScanSummaryDto {
  added: number;
  updated: number;
  unchanged: number;
  removed: number;
  errors: string[];
}

export interface SetLibraryFolderResponse {
  booksRoot: string;
  scan: FolderScanSummaryDto;
}

export interface ImportBookResultDto {
  fileName: string;
  /** PDFs are "queued": they join the catalog when their format job completes. */
  status: "imported" | "skipped" | "error" | "queued";
  bookId: string | null;
  title: string | null;
  reason: string | null;
  jobId: string | null;
}

export interface FormatJobDto {
  id: string;
  kind: "pdf-import" | "pdf-export";
  fileName: string;
  /** Imports have no book until they complete. */
  bookId: string | null;
  title: string | null;
  status: "queued" | "running" | "completed" | "error" | "cancelled";
  warning: string | null;
  error: string | null;
  createdAt: string;
}

export interface ImportBooksResponse {
  results: ImportBookResultDto[];
}

export interface UpdateBookMetadataRequest {
  title?: string | null;
  author?: string | null;
  series?: string | null;
  seriesIndex?: number | null;
  publisher?: string | null;
  publishedDate?: string | null;
  isbn?: string | null;
  description?: string | null;
  language?: string | null;
  tags?: string[] | null;
}

/** Single resume position: chapter + ms only, so it is independent of layout. */
export interface ReaderProgressDto {
  chapterIndex: number;
  ms: number;
  updatedAt: string;
}

export interface SaveReaderProgressRequest {
  chapterIndex: number;
  ms: number;
}

export interface ReaderBookmarkDto {
  id: string;
  chapterIndex: number;
  ms: number;
  /** The server truncates it to 160 characters. */
  excerpt: string | null;
  note: string | null;
  createdAt: string;
}

export interface CreateReaderBookmarkRequest {
  chapterIndex: number;
  ms: number;
  excerpt?: string | null;
  note?: string | null;
}

export interface ReaderSentenceDto {
  text: string;
  startMs: number;
  endMs: number;
}

export interface ReaderParagraphDto {
  mode: "sentence" | "paragraph";
  sentences: ReaderSentenceDto[];
}

export interface ReaderChapterDto {
  schemaVersion: number;
  chapterIndex: number;
  title: string;
  durationMs: number;
  chunks: { order: number; startMs: number; endMs: number }[];
  paragraphs: ReaderParagraphDto[];
}

export interface ChapterSummaryDto {
  index: number;
  title: string;
  charCount: number;
  wordCount: number;
  estimatedSeconds: number;
  isLikelyFrontMatter: boolean;
  excerpt: string;
}

export interface BookMetadataDto {
  publisher: string | null;
  publishedDate: string | null;
  description: string | null;
  isbn: string | null;
  subjects: string[];
  series: string | null;
  seriesIndex: number | null;
}

export interface ChapterPreviewDto {
  index: number;
  title: string;
  wordCount: number;
  estimatedSeconds: number;
  isLikelyFrontMatter: boolean;
  text: string;
  truncated: boolean;
}

export interface InspectedBookDto {
  uploadId: string;
  title: string;
  author: string;
  language: string;
  hasCover: boolean;
  coverUrl: string | null;
  chapters: ChapterSummaryDto[];
  folderName: string;
  metadata: BookMetadataDto | null;
  totalWordCount: number;
  totalEstimatedSeconds: number;
}

export interface StartConversionRequest {
  uploadId: string;
  chapterIndexes: number[];
  speed: number;
  translate: boolean;
  sourceLanguage: string | null;
  format: "opus" | "m4b";
}

export interface ConversionStateDto {
  status: "idle" | "running" | "completed" | "cancelled" | "error";
  stage: string;
  progressFraction: number;
  currentChapter: string;
  timing: string;
  bookTitle: string | null;
  outputPath: string | null;
  warning: string | null;
  error: string | null;
  logs: string[];
}
