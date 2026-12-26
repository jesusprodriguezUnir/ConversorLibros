# Proposal: Ebook Format Conversion and Kindle Delivery

## Why

The library only understands EPUB and can only turn a book into audio. PDFs cannot enter the library, a book cannot be exported as PDF, and getting books onto a Kindle Paperwhite means leaving the app and sending them one by one. This change makes the library behave more like Calibre: convert between PDF and EPUB, and send one book, a selection or the whole library to the user's Kindle.

## What Changes

- Convert PDF to EPUB on import. The resulting EPUB joins the library like any other book, so it can be read, turned into an audiobook or sent to the Kindle.
- Export any library EPUB as PDF from the book inspector.
- Use the locally installed Calibre command-line tools as the conversion engine. Calibre is optional, detected like ffmpeg, and its absence only disables the features that need it.
- Reject scanned PDFs (no text layer) with a clear message instead of importing an empty book.
- Send books to the Kindle through Amazon's Send to Kindle email address, using the user's own SMTP account.
- Send a single book, a multi-selection, or every book not sent yet. The queue is persistent, cancellable and resumable, and skips books already sent.
- Store the SMTP password encrypted for the current Windows user. It is never written to `settings.json` or returned by the API.
- Migrate the library database from schema version 1 to 2.

### Out of Scope

- OCR for scanned PDFs. It needs OCRmyPDF, Tesseract and Ghostscript; candidate for a later change.
- USB transfer. Recent Paperwhites connect over MTP and Kindles do not read EPUB copied over USB, so it needs an AZW3 conversion and testing on the real device.
- Amazon's unofficial Send to Kindle API (200 MB per file). It is undocumented and can break without notice.
- Formats other than EPUB and PDF, DRM removal, CLI and MAUI support, and sending audiobooks to the Kindle.

## Capabilities

### New Capabilities

- `ebook-format-conversion`: Calibre detection, PDF to EPUB and EPUB to PDF conversion, conversion queue and failure handling.
- `kindle-delivery`: Kindle and SMTP configuration, credential protection, single and bulk delivery, queue, size limits and history.

### Modified Capabilities

- `library-catalog`: PDF origin tracking for duplicate detection, and database schema migration.
- `library-api`: PDF files accepted by import, and book deletion blocked by pending work.
- `library-ui`: PDF import, PDF export, multi-selection and Kindle actions.
- `settings`: Calibre override and status, and `OutputRoot` changes blocked by pending work.

## Impact

- **Core:** new `IEbookConverter`, `CalibreLocator` and `CalibreEbookConverter`. No existing Core constructor changes, so the three composition roots are not affected by constructor updates.
- **Web:** new format job manager, Kindle delivery service and endpoints; changes to `BookImportService`, `LibraryFolderScanner`, `LibrarySchema`, `SqliteLibraryRepository`, `LibraryEndpoints` and `SettingsEndpoints`.
- **ClientApp:** changes in `features/library`, `features/settings` and `shared/api`.
- **New NuGet dependencies (Web only):** `MailKit` and `System.Security.Cryptography.ProtectedData`. Justified in `design.md`.
- **External tool:** Calibre, optional (`winget install calibre.calibre`).
- **Privacy:** sending a book uploads it to the user's mail provider and to Amazon. This is the first feature that sends book content off the machine, so it only runs on explicit user action.

## Rollback Plan

Revert the slice PRs in reverse order. The version 2 schema only adds a column and a table, which version 1 code ignores. Converted EPUBs are ordinary files in `BooksRoot` and stay valid.

## Success Criteria

- [ ] A text PDF with recognizable chapter headings enters the library as an EPUB with those chapters.
- [ ] A scanned PDF is rejected with an explanation and leaves no files in `BooksRoot`.
- [ ] A library EPUB can be exported and downloaded as PDF.
- [ ] A book sent from the app arrives on the user's Paperwhite.
- [ ] A bulk delivery interrupted halfway resumes without resending the books already sent.
- [ ] The SMTP password never appears in settings files, API responses or logs.
- [ ] Without Calibre, everything that worked before still works.
