# Tasks: Ebook Format Conversion and Kindle Delivery

## Review Workload Forecast

| Slice | Content | Estimated changed lines | Depends on |
|-------|---------|-------------------------|------------|
| 1 | Schema migration | ~200 | - |
| 2 | Calibre engine and settings | ~380 | - |
| 3 | Format jobs and PDF import | ~400 | 1, 2 |
| 4 | PDF export | ~220 | 3 |
| 5 | Format UI | ~320 | 3, 4 |
| 6 | Kindle configuration and SMTP | ~390 | - |
| 7 | Kindle queue | ~400 | 1, 2, 6 |
| 8 | Kindle UI | ~400 | 7 |

One PR per slice, 400-line budget. Slices 3, 7 and 8 are at the limit: ask before exceeding it. Strict TDD: in every slice, write the failing tests first and run them scoped.

## 1. Schema migration

- [x] 1.1 Test that a version 1 database with books, tags, progress and jobs reaches version 2 intact, and that a failed step keeps the previous version
- [x] 1.2 Split `LibrarySchema` into ordered steps run in one transaction; add `books.origin_sha256` (indexed) and `kindle_deliveries`
- [x] 1.3 Add `OriginSha256` to `BookRecord`, repository reads and writes, and `FindByOriginSha256Async`
- [x] 1.4 Preserve `OriginSha256` in `LibraryFolderScanner.BuildBookRecord`, with a rescan test

## 2. Calibre engine and settings

- [x] 2.1 Add `CalibreLocator` in Core with hermetic tests for override, `PATH`, `Program Files` and not found
- [x] 2.2 Add `IEbookConverter` and `CalibreEbookConverter`: argument list, exit code, timeout, process tree kill, `.partial` output
- [x] 2.3 Test argument building for both directions, including paths with spaces and non-ASCII characters
- [x] 2.4 Add the Calibre override to `WebSettings`, and the effective path and status to `SettingsResponse`

## 3. Format jobs and PDF import

- [x] 3.1 Add `FormatJobManager` (FIFO, single worker, cancellation) with a fake converter in tests
- [x] 3.2 Add the PDF import job: staging, conversion, scanned check, chapter warning, and handover to `BookImportService`
- [x] 3.3 Test the failure paths: scanned, corrupt, timeout, cancelled and duplicate origin, all leaving `BooksRoot` untouched
- [x] 3.4 Accept `.pdf` in `POST /api/library/import`, reporting `queued` or `error` per file
- [x] 3.5 Add `/api/formats/jobs`, `/api/formats/events` and cancel endpoints
- [x] 3.6 Return 409 for book deletion and `OutputRoot` changes while format jobs are pending

## 4. PDF export

- [x] 4.1 Add the export job writing to `.library-cache/<bookId>/formats/`, keyed by EPUB hash
- [x] 4.2 Add `POST` and `GET /api/library/{id}/formats/pdf`, with path containment and stale export tests

## 5. Format UI

- [x] 5.1 Add API client functions and types for format jobs and Calibre status
- [x] 5.2 Accept PDFs in the library import control and show job progress, warnings and errors
- [x] 5.3 Add PDF export and download to `BookInspectorPanel`, disabled with a hint when Calibre is missing
- [x] 5.4 Show the Calibre status and folder override in `SettingsPage`

## 6. Kindle configuration and SMTP

- [x] 6.1 Add `MailKit` and `System.Security.Cryptography.ProtectedData` to the Web project
- [x] 6.2 Add the Kindle settings store and the DPAPI credential store, testing that the password is in neither the JSON file nor any response
- [x] 6.3 Add `IKindleMailSender` and its MailKit implementation: mandatory TLS, announced size limit, streamed attachment
- [x] 6.4 Add `GET` and `PUT /api/kindle/settings` and `POST /api/kindle/test`, with address validation

## 7. Kindle queue

- [x] 7.1 Add the delivery repository: enqueue, already sent lookup by hash and recipient, state changes and startup recovery
- [x] 7.2 Add the prepared copy step with `ebook-meta`, falling back to the original EPUB
- [x] 7.3 Add `KindleDeliveryService`: sequential sending, pause between messages, isolated failures, pause on credential or quota errors
- [x] 7.4 Test partially sent libraries, resend, too large, cancel, restart and quota with a fake sender
- [x] 7.5 Add the `/api/kindle/deliveries` endpoints, and extend the 409 checks to pending deliveries

## 8. Kindle UI

- [x] 8.1 Add the Kindle section to `SettingsPage` with the connection test and the Amazon setup steps
- [x] 8.2 Add multi-selection to the table and grid views
- [x] 8.3 Add send actions for the inspector, the selection and the whole library, with the bulk confirmation
- [x] 8.4 Show delivery state per book and queue progress with cancel and resume

## 9. Verification

- [x] 9.1 Run the scoped tests of every slice, `npx tsc -b` and `dotnet build ConversorLibros.sln`
- [ ] 9.2 Import three real PDFs (novel, multi-column and scanned) and record the results
- [ ] 9.3 With the user's account and approval, send one book to the real Paperwhite and confirm that it arrives with the right title and cover
- [x] 9.4 Update `README.md`, `docs/guia-de-uso.md` and `CLAUDE.md`
