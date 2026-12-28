# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

EPUB (DRM-free) → personal Calibre-style library, read-along/text-only reader, and Spanish (`es-ES`) audiobook converter. Everything runs offline except the optional Kindle delivery by email. Personal use, Windows only. The active architecture design is `docs/superpowers/specs/2026-11-23-calibre-library-and-reader-design.md`; `docs/plan-libro-a-audiolibro.md` is the initial .NET pipeline plan and `docs/plan-original-instinct.md` is the superseded Python plan (reference only). Docs and user-facing strings are in Spanish; code and comments are in English.

## Commands

```bash
dotnet build ConversorLibros.sln
dotnet test tests/ConversorLibros.Core.Tests
dotnet test tests/ConversorLibros.Web.Tests
dotnet test tests/ConversorLibros.Core.Tests --filter "FullyQualifiedName~SpanishTextNormalizerTests"

# CLI (Windows x64: references the sherpa-onnx win-x64 native runtime)
dotnet run --project src/ConversorLibros.Cli -- convert book.epub --dry-run --chapters 1-3 --out ./out
dotnet run --project src/ConversorLibros.Cli -- convert book.epub --model-dir <piper_model_dir> --voice 0 --speed 1.0 --format opus --out ./out
dotnet run --project src/ConversorLibros.Cli -- convert book.epub --model-dir <piper_model_dir> --format m4b --delete-wav --out ./out

# Web UI (ASP.NET Core + React/Vite, default http://localhost:5180)
# Dev mode (starts backend on :5180 + Vite on :5173 and opens the browser):
.\dev.ps1
# Production build (single server on http://localhost:5180):
cd src/ConversorLibros.Web/ClientApp && npm install && npm run build
dotnet run --project src/ConversorLibros.Web

# App (MAUI, Windows only; ARCHIVED / not actively maintained, NOT in the .sln)
dotnet build src/ConversorLibros.App -f net10.0-windows10.0.19041.0
```

- `--dry-run` writes `out/dry-run.txt` (normalized + chunked text) without loading any model — use it to check reading errors.
- Non-dry runs require `--model-dir` containing a Piper `*.onnx`, `tokens.txt` and `espeak-ng-data/`.
- `--voice` is a numeric sherpa-onnx speaker id for Piper (default `"0"`).
- `--format` is `opus` (default) or `m4b`. `--delete-wav` removes the chapter WAVs after a successful export.
- Models, audio (`*.wav/*.mp3/*.m4b/*.opus`), `*.epub`, `cache/` and `out/` are git-ignored; never commit them.

## Output format

- **Opus (default):** a folder `<out>/<sanitized title>/` with one `NNN - <chapter title>.opus` per chapter (16 kbps mono, `-application voip`, Ogg container, Vorbis tags) plus `cover.jpg` or `cover.png` when the EPUB has a cover. Chapter titles are sanitized for Windows (reserved names such as `CON` are prefixed, 120-character cap).
- **M4B:** a single `<out>/<sanitized title>.m4b` (AAC 64k mono, chapter markers from an ffmetadata file, optional cover as attached picture). Needs ffmpeg.
- Exports are atomic per file: encode to `<file>.partial`, then move into place.

## ffmpeg

`FfmpegLocator.Locate()` resolves ffmpeg in this order: `PATH`, then the WinGet package `Gyan.FFmpeg*\*\bin\ffmpeg.exe` (latest version last), then the WinGet `Links` folder. The lookup is hermetic: `PATH` and `LOCALAPPDATA` are parameters, so tests do not depend on the machine. If ffmpeg is missing, the CLI prints a warning, keeps the WAVs and exits 0; the App shows the same warning and the WAV folder. Install with `winget install Gyan.FFmpeg`.

## Calibre

`CalibreLocator` finds the optional Calibre command-line tools (settings override first; same hermetic approach as ffmpeg). `CalibreEbookConverter` runs `ebook-convert` and `CalibreMetadataWriter` runs `ebook-meta`. Never parse their output, which is localized: success is the exit code plus validation of the result, because Calibre reports success even for image-only PDFs. Without Calibre, PDF import and export are unavailable and Kindle deliveries send the EPUB as is.

## Dependency pins

- `org.k2fsa.sherpa.onnx` (Core) and `org.k2fsa.sherpa.onnx.runtime.win-x64` (CLI, Web and App) are pinned to **1.13.8**. sherpa-onnx 2.x produced silent audio with the Piper models used here. Upgrade only after verifying non-silent output on a real chapter, and bump both packages together.

## Architecture

Three-layer split: `ConversorLibros.Core` (net10.0, platform-agnostic) is reused by three hosts — `ConversorLibros.Cli` (console), `ConversorLibros.App` (.NET MAUI, `net10.0-windows10.0.19041.0`, MVVM with CommunityToolkit.Mvvm) and `ConversorLibros.Web` (ASP.NET Core, see [Web host](#web-host)).

**Pipeline** (`Core/Abstractions/PipelineInterfaces.cs`, orchestrated by `Core/Services/BookConversionPipeline.cs`):

`IBookSource` (EpubBookSource: VersOne.Epub + AngleSharp, spine/TOC order) → `ITextNormalizer` (SpanishTextNormalizer: numbers, ordinals, roman numerals, abbreviations, dialogue dashes, optional per-book pronunciation dictionary) → optional `CachedChapterTranslator` (OllamaTranslator, source → `es`) → `IChunker` (SentenceChunker) → `IChunkCache` lookup → `ITtsEngine` (PiperSherpaTtsEngine via sherpa-onnx VITS) → `IChapterAssembler` (WavChapterAssembler, one WAV per chapter).

Packaging: `IAudiobookExporter` with `OpusFolderExporter` (default) and `M4bExporter`, both in Core. `AudiobookChapterResolver` maps chapter WAVs to titles (translated when the cache has them). `AudiobookLibrary.Scan` reads the output folder for the App's library screen.

Key invariants:
- `TextChunk.Hash` is SHA-256 of normalized text + voice + speed + model version. Model version is the `.onnx` file name, so swapping models invalidates the cache. `FileSystemChunkCache` (under `<out>/cache`) is what makes runs resumable — keep the hash deterministic.
- Translation cache keys (`OllamaTranslator.ModelVersion` / `PromptVersion`, `CachedChapterTranslator` key) are part of the same contract: changing a prompt or model requires bumping `PromptVersion`.
- Chapter assembly streams to disk with `FileStream`; do not buffer whole chapters in memory.
- Everything is `async` with `CancellationToken` and `IProgress<ConversionProgress>`.
- Process calls (ffmpeg) use `ProcessStartInfo.ArgumentList`, never a concatenated argument string.
- CLI composes the pipeline manually in `Cli/Program.cs`. The App registers its services in `App/MauiProgram.cs` via `builder.Services`; pipeline wiring lives in `App/Services/ConversionService.cs`. `ConversionRunner` in `Web/Services` is the third pipeline composition root. Changing a Core service constructor means updating all three call sites: `Cli/Program.cs`, `App/Services/ConversionService.cs` and `Web/Services/ConversionRunner.cs`.
- The App's Piper synthesis is synchronous, so `ConversionService` runs the whole pipeline inside `Task.Run`.
- The App reads its paths and Ollama settings from `AppSettings` (MAUI `Preferences`); the folder picker is the WinRT `FolderPicker` in `App/Platforms/Windows`.

## Web host

`ConversorLibros.Web` is the primary host: an ASP.NET Core server (default `http://localhost:5180`) that serves the React 19 / Vite / Tailwind v4 UI from `ClientApp` (built into `wwwroot`) and reuses Core through `ConversionRunner`. Progress is streamed over SSE at `/api/conversions/events`.

- **Calibre-style library & SQLite catalog:** `SqliteLibraryRepository` (backed by `<OutputRoot>/library.db` via `ILibraryContext` / `LibraryContext`, with SQLite connection pooling disabled so folder switches work cleanly on Windows) stores books, normalized Unicode search fields, tags, reading progress, and conversion job metadata. `BooksRoot` is a user-configured EPUB folder scanned recursively in-place by `LibraryFolderScanner` (never copying/modifying source EPUBs); `BookImportService` adds uploaded EPUBs into `BooksRoot` with SHA-256 deduplication; `LegacyLibraryImporter` registers pre-existing audiobooks under `OutputRoot` non-destructively. `PUT /api/settings` rejects `OutputRoot` changes with `409 Conflict` when a conversion is active or queued, or Kindle deliveries are pending.
- **Catalog backups (`LibraryBackup`):** `LibraryContext` copies `library.db` with `VACUUM INTO` to `<OutputRoot>/.library-backups/`: `library-<date>.db` on the first use of each day (14 kept; a failure is only logged) and `library-v<N>-<date>.db` before a schema upgrade (never deleted; a failure stops the upgrade).
- **Library endpoints (`LibraryEndpoints`):** `GET /api/library/catalog` (filtered/sorted query + author/series/tag facets), `PUT /api/library/folder` (set `BooksRoot` and scan), `POST /api/library/scan`, `POST /api/library/import` (multipart EPUB import), `GET`/`PATCH`/`DELETE /api/library/{id}`, `PUT /api/library/{id}/cover`, plus `GET /api/library/{id}/cover`, `GET /api/library/{id}/download`, `POST /api/library/{id}/open`, and legacy `GET /api/library`. Frontend (`ClientApp/src/features/library/`) implements a 3-pane Calibre layout (facets sidebar, table/cover-grid catalog, detail inspector + metadata editor).
- **Format jobs (`Services/Formats/`):** `FormatJobManager` is an in-memory FIFO with one worker, separate from audiobook conversions, exposed at `/api/formats` (`/jobs`, `/jobs/{id}/cancel`, SSE `/events`). PDFs are converted to EPUB on import and are not kept; `books.origin_sha256` detects repeated PDFs. `POST`/`GET /api/library/{id}/formats/pdf` exports and downloads a PDF, cached in `.library-cache/<bookId>/formats/<epubSha256>.pdf`.
- **Kindle delivery (`Services/Kindle/`):** `/api/kindle/settings`, `/test` and `/deliveries` (`dryRun` only counts; plus `/events`, `/cancel`, `/resume`). `KindleDeliveryService` sends one book per message from the `kindle_deliveries` table. Settings live in `%LOCALAPPDATA%\ConversorLibros\kindle.json` and the password in `kindle.credential` (DPAPI), never in `settings.json` nor in a response. Invariants: starting the app sends nothing (queued books stay paused); a delivery interrupted while sending ends as `failed` and is never resent automatically; "already sent" means the same EPUB hash and recipient; the recipient is always the configured one; POST deliveries only accept JSON; `sent` means accepted by the mail server, not received.
- **Per-book layout:** `<OutputRoot>/<SanitizeComponent(title)>/` for converted audiobooks (final `.opus` files + cover or `.m4b`, with `work/` for chapter WAVs, `cache/`, `translation-cache/`), plus `<OutputRoot>/.library-cache/<bookId>/` for extracted covers and lazy text-only reader sidecars.
- **Model auto-detection:** `PiperModelLocator.Resolve` uses the configured `piperModelDir` when valid; otherwise it probes `models/` folders near the executable and content root, then `%LOCALAPPDATA%\ConversorLibros\models`. The result is exposed as `effectivePiperModelDir` / `piperAutoDetected` in `SettingsResponse` and is never written to `settings.json`.
- **Download:** `GET /api/library/{id}/download` streams an `.m4b` file, or zips the `.opus` files and cover of an opus book. The path is checked for containment under `OutputRoot`.
- **Book metadata:** `EpubBookSource.BuildMetadata` fills `Book.Metadata` (`BookMetadata`: publisher, publication date, plain-text description, ISBN, subjects, series and index). Calibre's `0101-01-01` date is dropped, ISBN is accepted only from ISBN-scheme or `urn:isbn:` identifiers, and series indexes parse with `InvariantCulture`. The inspect response returns it as `metadata`.
- **Reader (read-along + text-only):** `ReaderEndpoints` (sidecar data in `<book>/reader/`, written by `ReaderSidecarWriter` for converted books or lazily on demand by `TextOnlyReaderSidecarWriter` for unconverted EPUBs, read through `ReaderStore`) exposes under `/api/library/{id}`: `GET /reader` (index), `GET /reader/chapters/{n}` (chapter JSON, 422 if corrupt), `GET /chapters/{n}/audio` (opus, range requests), `GET`/`PUT /reader/progress` (one chapter + ms, 204 when none) and `GET`/`POST /reader/bookmarks` plus `PUT`/`DELETE /reader/bookmarks/{guid}` (excerpt capped at 160, corrupt file reads as empty, newer schema version answers 409). Frontend in `ClientApp/src/features/reader/`: `ReaderPage` supports both text-only mode and synced audio mode, composing `useAudioSync` (audio + sentence highlight), `useAutoFollow`, `usePagination`/`useReanchor` (column pagination), `useReaderProgress` (resume) and `useBookmarks`; UI pieces are `ReaderToc`, `ReaderToolbar`, `AppearancePanel` and `BookmarksPanel`.
- **Chapter stats and preview:** `BookDtoMapper` normalizes text with `SpanishTextNormalizer` for word counts, so the numbers match the audio. `ChapterTextStatistics` holds the 150 wpm estimate and the front-matter heuristic (under 150 words, or a whole-title match). `GET /api/books/{uploadId}/chapters/{index}` returns the normalized text, capped at 4000 characters.

Tests are xUnit in `tests/ConversorLibros.Core.Tests` (Core) and `tests/ConversorLibros.Web.Tests` (Web host). Frontend tests use Vitest (`npx vitest run <path>`). The plan requires the normalizer to stay fully covered by unit tests.
