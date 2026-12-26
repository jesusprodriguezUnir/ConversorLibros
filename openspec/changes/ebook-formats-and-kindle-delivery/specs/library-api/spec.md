## ADDED Requirements

### Requirement: PDF files in import
`POST /api/library/import` MUST also accept `.pdf` files, alone or mixed with EPUBs. Each accepted PDF MUST report `queued` with the id of its format job. When Calibre is not available, each PDF MUST report `error` with the install suggestion while the EPUBs in the same request are still imported.

#### Scenario: Mixed upload
- **GIVEN** a request with one new EPUB and one new PDF, and Calibre installed
- **WHEN** it is posted to import
- **THEN** the EPUB reports `imported` and the PDF reports `queued` with a job id

#### Scenario: Mixed upload without Calibre
- **GIVEN** the same request and no Calibre
- **WHEN** it is posted to import
- **THEN** the EPUB reports `imported` and the PDF reports `error` with the install suggestion

## MODIFIED Requirements

### Requirement: Book detail, edit and delete
`GET /api/library/{id}` MUST return the book or 404 `Libro no encontrado.`. `PATCH /api/library/{id}` MUST update editable metadata. `DELETE /api/library/{id}` MUST return 404 for an unknown book and 409 while the book has an active or queued audiobook conversion, format conversion or Kindle delivery.

#### Scenario: Delete during conversion
- GIVEN a book with a queued conversion
- WHEN deleted
- THEN the response is 409 and the book remains

#### Scenario: Delete during Kindle delivery
- GIVEN a book queued for the Kindle
- WHEN deleted
- THEN the response is 409 and the book remains
