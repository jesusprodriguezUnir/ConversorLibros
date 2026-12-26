## ADDED Requirements

### Requirement: PDF origin tracking
A book created from a PDF MUST keep the SHA-256 of the original PDF, and later scans or metadata edits MUST preserve it. Importing a PDF whose SHA-256 matches the origin of an existing book MUST report `skipped` with reason `duplicate` without converting it again.

#### Scenario: Same PDF imported twice
- **GIVEN** a book created from a PDF
- **WHEN** the same PDF is imported again
- **THEN** the result is `skipped` with reason `duplicate` and no conversion runs

#### Scenario: Origin survives a scan
- **GIVEN** a book created from a PDF whose EPUB file has changed on disk
- **WHEN** the folder is scanned
- **THEN** the book is updated and still keeps its PDF origin

### Requirement: Database migration
Opening a library database from an earlier schema version MUST upgrade it in a single transaction and keep all existing books, tags, reading progress and jobs. A failed upgrade MUST leave the database at its previous version.

#### Scenario: Existing library
- **GIVEN** a version 1 database with books, tags and reading progress
- **WHEN** the new version opens it
- **THEN** all of them are still present and the database is at version 2
