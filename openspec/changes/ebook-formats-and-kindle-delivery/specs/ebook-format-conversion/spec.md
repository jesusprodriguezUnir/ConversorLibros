## Purpose

Converts books between PDF and EPUB with the locally installed Calibre tools, so PDFs can join the library and library books can be exported as PDF.

## ADDED Requirements

### Requirement: Calibre detection
The system MUST locate Calibre from the configured override, then `PATH`, then the standard Calibre installation folders. When Calibre is not found, format conversion MUST be reported as unavailable with a Spanish message suggesting `winget install calibre.calibre`, and every feature that does not need Calibre MUST keep working.

#### Scenario: Calibre installed in the default folder
- **GIVEN** Calibre is installed in its default folder and is not on `PATH`
- **WHEN** the conversion status is requested
- **THEN** conversion is reported as available with the detected path

#### Scenario: Calibre missing
- **GIVEN** Calibre is not installed
- **WHEN** the user imports an EPUB
- **THEN** the import succeeds as before
- **AND** format conversion is reported as unavailable with the install suggestion

### Requirement: PDF to EPUB conversion
The system MUST convert an imported PDF into an EPUB stored in `BooksRoot` and register it as a library book. The PDF supplied by the user MUST NOT be modified. The EPUB MUST only appear in `BooksRoot` after the conversion and its validation succeed.

#### Scenario: Text PDF
- **GIVEN** a PDF with a text layer
- **WHEN** its conversion completes
- **THEN** the EPUB is in `BooksRoot` and the book is in the catalog

#### Scenario: Conversion fails
- **GIVEN** a corrupt or password-protected PDF
- **WHEN** its conversion fails
- **THEN** the job ends as `error` with a Spanish message
- **AND** `BooksRoot` contains no new file

### Requirement: Chapter detection in converted PDFs
PDF to EPUB conversion MUST detect chapter headings written as common Spanish or English chapter words and use them as chapter boundaries and titles. When no heading is detected, the conversion MUST still succeed and MUST carry a warning that the book has no detected chapters.

#### Scenario: Recognizable headings
- **GIVEN** a PDF whose chapters start with `Capítulo 1`, `Capítulo 2` and `Capítulo 3`
- **WHEN** it is converted
- **THEN** the resulting book has those three chapters with those titles

#### Scenario: No recognizable headings
- **GIVEN** a text PDF without chapter headings
- **WHEN** it is converted
- **THEN** the job completes with the warning that no chapters were detected

### Requirement: Scanned PDF rejection
The system MUST reject a PDF whose conversion yields no meaningful text, even when the conversion tool reports success. The error MUST explain in Spanish that the PDF appears to be scanned and needs OCR.

#### Scenario: Image-only PDF
- **GIVEN** a PDF made only of page images
- **WHEN** it is converted
- **THEN** the job ends as `error` with the scanned PDF explanation
- **AND** no book is added to the library

### Requirement: EPUB to PDF export
`POST /api/library/{id}/formats/pdf` MUST queue the export of a book's EPUB and return 202, or 404 when the book is unknown or has no EPUB. `GET /api/library/{id}/formats/pdf` MUST return the exported PDF, or 404 when there is no export for the current EPUB. The source EPUB MUST NOT be modified, and the PDF MUST NOT be written to `BooksRoot`.

#### Scenario: Export and download
- **GIVEN** a library book with an EPUB
- **WHEN** its PDF export completes and the PDF is requested
- **THEN** the PDF is returned as a download named after the book

#### Scenario: EPUB changed after the export
- **GIVEN** a book exported to PDF whose EPUB has since changed
- **WHEN** the PDF is requested
- **THEN** the response is 404 until the book is exported again

### Requirement: Format job queue
Format conversions MUST run one at a time in a queue independent of audiobook conversion. Each job MUST be `queued`, `running`, `completed`, `cancelled` or `error`. `GET /api/formats/jobs` MUST return the current jobs, `GET /api/formats/events` MUST stream their changes, and `POST /api/formats/jobs/{jobId}/cancel` MUST request cancellation.

#### Scenario: Audiobook conversion in progress
- **GIVEN** an audiobook conversion is running
- **WHEN** a PDF is imported
- **THEN** its format conversion runs without waiting for the audiobook

#### Scenario: Cancel a running conversion
- **GIVEN** a running format conversion
- **WHEN** it is cancelled
- **THEN** the external process stops, temporary files are removed and the job ends as `cancelled`

### Requirement: Conversion timeout
A format conversion that exceeds its time limit MUST be stopped and MUST end as `error` with a Spanish timeout message, so that it does not block the queue.

#### Scenario: Stuck conversion
- **GIVEN** a conversion that never finishes
- **WHEN** the time limit is reached
- **THEN** the job ends as `error` and the next queued job starts
