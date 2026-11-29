# library-catalog Specification

## Purpose
Keeps the SQLite library database in sync with the books on disk: scans the `BooksRoot` folder, imports uploaded EPUBs without duplicates, registers legacy audiobook folders under `OutputRoot`, and answers filtered and sorted catalog queries. Implemented by `LibraryFolderScanner`, `BookImportService`, `LegacyLibraryImporter`, `SqliteLibraryRepository` and `LibraryContext` (Web).

## Requirements

### Requirement: In-place folder scanning
`LibraryFolderScanner.ScanAsync` MUST scan `BooksRoot` recursively without copying or modifying source EPUBs. It MUST skip files whose last-write time matches the stored value within 1 second, and MUST compute SHA-256 and reload metadata for new or changed files. Per-file errors MUST be collected in the summary and MUST NOT stop the scan. An empty or missing `BooksRoot` MUST yield a zero summary.

#### Scenario: Unchanged file
- GIVEN an EPUB already in the library with the same write time
- WHEN the folder is scanned
- THEN it is counted as unchanged and not re-parsed

#### Scenario: Bad file
- GIVEN a corrupt EPUB in the folder
- WHEN scanned
- THEN the error is listed and the other books are still processed

### Requirement: Removed EPUB reconciliation
Books under `BooksRoot` whose EPUB is gone MUST be deleted when their audio status is `none`. Otherwise they MUST be kept with `HasEpub` false and the EPUB path cleared.

#### Scenario: EPUB deleted with audio
- GIVEN a book with audio status `ready` whose EPUB was removed
- WHEN scanned
- THEN the record remains with `HasEpub` false

### Requirement: Duplicate-safe import
`BookImportService.AddToFolderAsync` MUST skip an uploaded EPUB whose SHA-256 already exists in the library, reporting `skipped` with reason `duplicate`. A successful copy MUST report `imported`, and a failure MUST report `error`. File names MUST be sanitized, falling back to `libro`.

#### Scenario: Duplicate upload
- GIVEN an EPUB with the same hash as an existing book
- WHEN imported
- THEN the result is `skipped` with reason `duplicate`

### Requirement: Legacy audiobook registration
`LegacyLibraryImporter.SyncAsync` MUST register Opus or M4B folders under `OutputRoot` that are not yet in the library with audio status `ready` and format `opus` or `m4b`. It MUST run before each catalog query.

#### Scenario: Legacy Opus folder
- GIVEN an Opus book folder under `OutputRoot` not in the database
- WHEN the catalog is requested
- THEN the book is added with audio status `ready`

### Requirement: Catalog query and sorting
The repository MUST support free-text search over normalized Unicode fields, filters by author, series, tag and audio status, and sorting by title (default), author, series, created date or last-read date, ascending or descending. The catalog response MUST include author, series and tag facets. Audio status defaults to `none`.

#### Scenario: Default sort
- GIVEN books with different titles
- WHEN the catalog is queried without a sort
- THEN books are ordered by title

### Requirement: Library database location
The library database MUST be `library.db` under `OutputRoot`. Connection pooling MUST be disabled so folder switches work on Windows.

#### Scenario: Folder change
- GIVEN `OutputRoot` is switched to another folder
- WHEN the library is opened
- THEN the database is created or opened in the new root
