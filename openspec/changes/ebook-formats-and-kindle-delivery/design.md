# Design: Ebook Format Conversion and Kindle Delivery

## Context

See `proposal.md` for motivation and scope. Relevant current state:

- `LibraryFolderScanner` and `BookImportService` only handle `*.epub`; duplicates are detected through `books.source_sha256`, the hash of the EPUB.
- `ConversionJobManager` allows a single active job and answers 409 to a second one.
- `LibrarySchema` runs one DDL block whenever `user_version < CurrentVersion`. There is no step-by-step migration yet.
- ffmpeg is the precedent for optional external tools: a hermetic locator, a settings override and a Spanish install hint.

### Findings from testing Calibre 7.22 on this machine

Tested with a synthetic three-chapter Spanish book (Markdown → EPUB → PDF → EPUB) and an image-only PDF:

| Test | Result |
|------|--------|
| EPUB → PDF | Works, about 8 s |
| PDF → EPUB, default options | Text and accents kept, but **all headings lost** (4 → 0) |
| PDF → EPUB, `--enable-heuristics` | Headings recovered (4), but the table of contents has no chapters |
| PDF → EPUB, heuristics plus an expression matching any element (`//*`) | Three chapters recovered, but each one duplicated in the table of contents, because the heading and its inner `<b>` both match |
| PDF → EPUB, heuristics plus an expression limited to `h:h1`-`h:h3` and `h:p` | Exactly three chapters, also when read through the app's CLI dry run |
| Image-only PDF → EPUB | **Exit code 0** with an EPUB containing 0 characters of text |
| Unsupported output format | Exit code 1 |

Calibre's help and messages come out in Spanish on this machine, so its output text is not a stable interface.

## Goals / Non-Goals

**Goals**
- Keep Core platform-agnostic and leave existing Core constructors untouched.
- Make a converted PDF an ordinary library book, with no PDF-specific paths in the reader or the audio pipeline.
- Never send the same book twice by accident, including after a crash.

**Non-Goals**
- High-fidelity PDF conversion. Multi-column layouts, tables and formulas will come out poorly.
- A generic plugin system for formats or devices.

## Decisions

### D1. Calibre's `ebook-convert` as the engine
`IEbookConverter` in Core, implemented by `CalibreEbookConverter`, which runs the process with `ProcessStartInfo.ArgumentList`.

- **Alternatives:** PdfPig plus a custom EPUB writer (we would have to rebuild paragraph joining, header removal and chapter detection); an HTML-to-PDF library or headless browser (covers only one direction and adds a heavy dependency).
- **Why:** it covers both directions, is already installed here, and stays an optional external process like ffmpeg.
- Success is decided by exit code plus validation of the output file, never by parsing messages. Progress is therefore indeterminate.

### D2. PDF import options and validation
Use `--enable-heuristics` and this `--chapter` expression, verified in the tests above:

```
//*[(self::h:h1 or self::h:h2 or self::h:h3 or self::h:p) and re:test(normalize-space(.), '^(cap[ií]tulo|chapter|parte|pr[oó]logo|ep[ií]logo)\b.{0,60}$', 'i')]
```

The `h:` prefix is required: Calibre's documents are namespaced XHTML, and without it the expression matches nothing and fails silently.

After conversion, load the EPUB with `EpubBookSource` and:
- reject it as scanned when it has fewer than 200 non-whitespace characters in total;
- add the "no chapters detected" warning when no chapter has a title that matches the chapter expression and also appears in its text. `EpubBookSource` names untitled chapters `Capítulo N`, so the title alone would always look detected.

The scanned check must exist because Calibre reports success for image-only PDFs.

### D3. PDFs are converted on import, not catalogued
The PDF goes to staging, is converted there, and the validated EPUB is handed to the existing import path. The catalog keeps one format per book.

- **Alternative:** cataloguing PDFs as first-class books, as Calibre does. This touches the reader, scanner, facets and audio pipeline for little benefit.
- **Consequence:** the original PDF is not kept by the app, and folder scans keep ignoring PDFs in `BooksRoot`.

### D4. Duplicate detection by PDF origin
Calibre does not promise byte-identical output, so the EPUB hash cannot identify a repeated PDF. Add a nullable `books.origin_sha256`. `LibraryFolderScanner.BuildBookRecord` rebuilds the whole record, so it must copy this field from the existing one or a scan would erase it.

### D5. PDF exports live in the library cache
Path: `<OutputRoot>/.library-cache/<bookId>/formats/<epubSha256>.pdf`, written as `<epubSha256>.partial.pdf` and then moved (`ebook-convert` picks the format from the extension, so `.partial` cannot come last). Keying by the EPUB hash invalidates stale exports, and deleting a book already removes its cache folder.

### D6. A separate queue for format jobs
`FormatJobManager` is an in-memory FIFO with a single worker. Reusing `ConversionJobManager` would block PDF imports for hours during an audiobook conversion. Jobs are not persisted: they are short and can be repeated. The time limit is 15 minutes, and cancellation kills the entire process tree. Live updates use SSE, as conversions already do.

### D7. Email as the delivery channel

| Channel | Limit | Verdict |
|---------|-------|---------|
| Send to Kindle by email | 50 MB per message | **Chosen.** Documented by Amazon and accepts EPUB |
| Unofficial API (`stkclient`) | 200 MB per file | Rejected: undocumented, Python, interactive Amazon sign-in |
| USB | None | Later change: needs AZW3, MTP support and real-device testing |
| Send to Kindle web page | 200 MB per file | Suggested to the user for oversized books |

### D8. MailKit for SMTP
- `System.Net.Mail.SmtpClient` does not support implicit TLS (port 465), and does not expose the size limit the server announces, which the size check needs.
- `calibre-smtp` takes the password as a process argument, visible to other processes, and would make Calibre mandatory for sending.

MailKit sits behind an `IKindleMailSender` interface so tests never open a network connection. The library's protocol logger stays disabled.

### D9. Separate Kindle configuration, password protected with DPAPI
Non-secret values go to `%LOCALAPPDATA%\ConversorLibros\kindle.json`, and the password to `kindle.credential`, encrypted with `ProtectedData` in `CurrentUser` scope. Both use the temporary-file-then-move pattern.

- **Why not `WebSettings`:** `GET /api/settings` returns that record whole, so a secret there is one oversight away from leaking.
- **Alternative:** Windows Credential Manager. Same protection level, but needs P/Invoke or another package.

The host has no authentication and listens on localhost. The recipient is therefore fixed by configuration, and delivery endpoints only accept JSON bodies, which blocks simple cross-site form posts.

### D10. Persistent delivery queue
New table `kindle_deliveries`: `id`, `book_id` (cascade delete), `epub_sha256`, `recipient`, `status`, `error_message`, `created_at`, `finished_at`.

- States: `queued`, `sending`, `sent`, `failed`, `too_large`, `cancelled`.
- "Already sent" means a `sent` row with the same EPUB hash and recipient. Hashing the library file, not the prepared copy, keeps this stable.
- `sending` is committed before contacting the server. If the app dies in that window, we cannot know whether the message left, so startup marks it `failed` and lets the user decide.
- Queued rows stay paused after a restart: starting the app must not send email on its own.
- One message per book isolates failures. The pause between messages is a constant, 5 seconds initially.

### D11. Prepared copy with `ebook-meta`
Catalog edits live only in SQLite, so the raw EPUB would reach the Kindle with its old title. Users also report Send to Kindle rejecting EPUBs with a missing or invalid language. When Calibre is available, copy the EPUB to staging and apply title, author and language there. If `ebook-meta` fails, send the original.

### D12. Schema migration by steps
Turn `EnsureCreated` into ordered steps. All pending steps and the `user_version` update run in a single transaction, so a failure leaves the database at the version it had: step 1 is the current DDL, step 2 adds `origin_sha256` and `kindle_deliveries`.

## Risks / Trade-offs

- [PDF conversion quality varies widely] → State it in the import UI, warn when no chapters are detected, and let the user review the book before converting it to audio.
- [Chapter expression misses numbered or unusual headings] → Warning instead of failure; extend the expression with real cases.
- [Mail provider limits below Amazon's 50 MB; Gmail documents 25 MB] → Use the size announced by the server and compare the encoded size, about a third larger than the file.
- [Provider blocks a bulk delivery for volume] → Pause the queue on quota errors and resume later without resending.
- [`sent` does not mean received] → Explicit wording and a link to Amazon's approved sender list.
- [Provider requires an app password] → Explain it next to the password field.
- [Copyright and privacy] → Only DRM-free books, only to the user's own Kindle, only on explicit action.

## Migration Plan

1. Deliver the slices in `tasks.md` in order. Format conversion and Kindle delivery are independent after the schema slice.
2. The database upgrades on first open. Back up `library.db` before the first run of the new version.
3. Rollback: revert the PRs. Version 1 code opens a version 2 database because it only checks `version >= CurrentVersion` and ignores the additions.

## Open Questions

- Which Paperwhite generation is the target? It does not affect email delivery; it decides between MTP and mass storage in a later USB change.
