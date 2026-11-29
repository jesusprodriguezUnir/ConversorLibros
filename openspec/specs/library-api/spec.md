# library-api Specification

## Purpose
HTTP API for the library under `/api/library`: catalog listing, folder configuration, scans, EPUB import, book metadata and cover, download and open actions. Implemented by `LibraryEndpoints` (Web).

## Requirements

### Requirement: Catalog listing
`GET /api/library/catalog` MUST accept `q`, `author`, `series`, `tag`, `audioStatus`, `sort` and `dir`, MUST run the legacy importer first, and MUST return a `LibraryCatalogResponse` with books and facets.

#### Scenario: Filtered catalog
- GIVEN books by two authors
- WHEN the catalog is requested with `author` set to one of them
- THEN only that author's books are returned

### Requirement: Library folder configuration
`PUT /api/library/folder` MUST set `BooksRoot` and run a scan. It MUST return 400 when the folder does not exist. `POST /api/library/scan` MUST run a scan and return its summary.

#### Scenario: Missing folder
- GIVEN a path that does not exist
- WHEN set as the folder
- THEN the response is 400

### Requirement: EPUB import endpoint
`POST /api/library/import` MUST accept multipart EPUB uploads, copy them into `BooksRoot` through the duplicate-safe import, and return 400 with a message for invalid input.

#### Scenario: Import a new EPUB
- GIVEN a valid EPUB not yet in the library
- WHEN posted to import
- THEN the book is added to the catalog

### Requirement: Book detail, edit and delete
`GET /api/library/{id}` MUST return the book or 404 `Libro no encontrado.`. `PATCH /api/library/{id}` MUST update editable metadata. `DELETE /api/library/{id}` MUST return 404 for an unknown book and 409 while the book has an active or queued conversion.

#### Scenario: Delete during conversion
- GIVEN a book with a queued conversion
- WHEN deleted
- THEN the response is 409 and the book remains

### Requirement: Cover management
`GET /api/library/{id}/cover` MUST return the cover image or 404. `PUT /api/library/{id}/cover` MUST store the uploaded cover via a temporary file and then move it into place, returning 204.

#### Scenario: Replace cover
- GIVEN a book with no cover
- WHEN a cover image is PUT
- THEN the response is 204 and the cover is served by GET

### Requirement: Download and open
`GET /api/library/{id}/download` MUST return 404 `Audiolibro no encontrado.` for unknown books. For an M4B book it MUST stream the file; for an Opus book it MUST return a zip of the `.opus` files and cover. The resolved path MUST stay under `OutputRoot`. `POST /api/library/{id}/open` MUST open the book's folder on the host.

#### Scenario: Opus book download
- GIVEN an Opus book
- WHEN downloaded
- THEN the response is a zip containing its chapter files and cover
