# epub-ingestion Specification

## Purpose
Loads a DRM-free EPUB into the in-memory `Book` model (ordered chapters with plain text, metadata and cover), and exposes the Web inspect and chapter-preview endpoints built on that model. Implemented by `EpubBookSource` (Core) and `BookEndpoints` / `UploadedBookStore` (Web).

## Requirements

### Requirement: Chapter selection
The EPUB source MUST read documents in spine order and MUST exclude documents whose EPUB type is one of copyright-page, dedication, acknowledgments, toc, index or landmarks, documents whose title is in the boilerplate title list, and documents whose extracted text is shorter than 40 characters.

#### Scenario: Front matter is excluded
- GIVEN an EPUB whose spine starts with a copyright page and a table of contents, followed by chapter text
- WHEN the book is loaded
- THEN only the chapter text documents appear in `Book.Chapters`

#### Scenario: Very short document is skipped
- GIVEN a spine document whose text is 30 characters long
- WHEN the book is loaded
- THEN that document is not included in `Book.Chapters`

### Requirement: Chapter numbering and titles
Retained chapters MUST be numbered sequentially from 1 in the order they are kept. A chapter title MUST come from the navigation (TOC) entry for its document when one exists; otherwise from the first h1-h3 heading in the document; otherwise it MUST be `Capítulo N` where N is the chapter number.

#### Scenario: Title from navigation
- GIVEN a document referenced by a TOC entry titled "Prólogo"
- WHEN the book is loaded
- THEN that chapter's title is "Prólogo"

#### Scenario: Title fallback
- GIVEN a retained document with no TOC entry and no h1-h3 heading, as the third kept chapter
- WHEN the book is loaded
- THEN its title is "Capítulo 3"

### Requirement: Plain text extraction
Chapter text MUST be extracted from the document HTML as plain text: footnote markup MUST be removed, block elements MUST become paragraph breaks, whitespace inside paragraphs MUST be collapsed, and paragraphs MUST be joined with a blank line (`\n\n`). The result is stored in `Chapter.RawText`.

#### Scenario: Paragraphs are separated
- GIVEN a document with two `<p>` elements
- WHEN its text is extracted
- THEN the two paragraphs are separated by `\n\n` in `Chapter.RawText`

### Requirement: Book metadata extraction
`BuildMetadata` MUST populate publisher, published date, plain-text description, subjects and ISBN when the EPUB provides them. A published date of `0101-01-01` MUST be dropped, and a date from the `publication` event MUST be preferred. ISBN MUST be accepted from ISBN-scheme identifiers and `urn:isbn:` identifiers.

#### Scenario: Calibre placeholder date is dropped
- GIVEN metadata whose published date is `0101-01-01`
- WHEN metadata is built
- THEN `PublishedDate` is null

#### Scenario: ISBN from urn identifier
- GIVEN an identifier `urn:isbn:9781234567890`
- WHEN metadata is built
- THEN `Isbn` is `9781234567890`

### Requirement: Series metadata
Series MUST be read from the EPUB3 `belongs-to-collection` element with its `group-position` refinement, with Calibre series meta tags as fallback. Series indexes MUST be parsed with the invariant culture.

#### Scenario: Series index uses a dot decimal
- GIVEN a Calibre series index written with a dot decimal separator
- WHEN metadata is built under any current culture
- THEN the series index parses to the same numeric value

### Requirement: Web EPUB inspection
`POST /api/books/inspect` MUST accept a multipart upload with an `.epub` file, MUST store the parsed book in `UploadedBookStore` under an upload id, and MUST return the book summary with per-chapter word counts and estimated seconds. Word counts MUST be computed on normalized text.

#### Scenario: Valid EPUB

#### Scenario: Valid EPUB
- GIVEN a valid `.epub` upload
- WHEN it is posted to `/api/books/inspect`
- THEN the response is 200 with an `uploadId` and the chapter list

### Requirement: Inspection upload validation
The inspect endpoint MUST flag chapters with fewer than 150 words or whose title matches the whole-title rule as front matter. A missing file, a non-`.epub` extension or an unreadable EPUB MUST return 400 with a Spanish error message.

#### Scenario: Wrong extension
- GIVEN an upload named `book.pdf`
- WHEN it is posted
- THEN the response is 400

### Requirement: Chapter preview
`GET /api/books/{uploadId}/chapters/{index}` MUST return the chapter's normalized (not translated) text, truncated to 4000 characters with a `truncated` flag. An unknown upload or chapter index MUST return 404. `GET /api/books/{uploadId}/cover` MUST return the cover image when one exists and 404 otherwise.

#### Scenario: Long chapter is truncated
- GIVEN a chapter with 10000 characters of text
- WHEN its preview is requested
- THEN the text has 4000 characters and `truncated` is true

#### Scenario: Unknown upload
- GIVEN an upload id that is not in the store
- WHEN the chapter preview is requested
- THEN the response is 404
