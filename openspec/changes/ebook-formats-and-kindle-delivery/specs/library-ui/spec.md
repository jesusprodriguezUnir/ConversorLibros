## ADDED Requirements

### Requirement: PDF import and export
The library page MUST accept PDF files in its import control and show the progress, warnings and errors of their conversion. The inspector MUST offer PDF export for books with an EPUB. When Calibre is not available, both MUST explain how to install it.

#### Scenario: PDF finishes converting
- **GIVEN** a PDF imported from the library page
- **WHEN** its conversion completes
- **THEN** the new book appears in the catalog without reloading the page

#### Scenario: Export without Calibre
- **GIVEN** Calibre is not installed
- **WHEN** the user opens the inspector of a book
- **THEN** PDF export is disabled with the install suggestion

### Requirement: Multi-selection
The catalog MUST allow selecting several books in both table and cover-grid views, selecting all the books in the current filter, and clearing the selection. Selecting books MUST NOT change which book the inspector shows.

#### Scenario: Select filtered books
- **GIVEN** a catalog filtered by an author with five books
- **WHEN** the user selects all
- **THEN** only those five books are selected

### Requirement: Kindle actions
The library page MUST offer sending to the Kindle from the inspector, for the current selection and for the whole library. A bulk delivery MUST ask for confirmation showing how many books will be sent and skipped. Each book MUST show its latest delivery state.

#### Scenario: Send the whole library
- **GIVEN** a library with books not yet sent
- **WHEN** the user chooses to send the whole library
- **THEN** a confirmation shows the number of books to send and to skip before anything is sent

#### Scenario: Kindle not configured
- **GIVEN** no Kindle configuration
- **WHEN** the user chooses to send a book
- **THEN** the interface leads to the Kindle section in Settings

### Requirement: Kindle settings section
The settings page MUST allow editing the Kindle configuration, testing the connection, and seeing whether a password is stored without showing it. It MUST explain how to find the Kindle address and approve the sender address in Amazon.

#### Scenario: Stored password
- **GIVEN** a stored SMTP password
- **WHEN** the settings page is opened
- **THEN** the password field is empty and indicates that a password is stored

## MODIFIED Requirements

### Requirement: Settings screen
The settings page MUST show the effective Piper model, ffmpeg and Calibre status, allow browsing folders through the folder browser modal, and test the Ollama connection with a health badge.

#### Scenario: Ollama health
- GIVEN the settings page is open
- WHEN the connection test runs
- THEN the health badge shows connected or not connected

#### Scenario: Calibre status
- GIVEN Calibre is installed
- WHEN the settings page is opened
- THEN it shows Calibre as available with its path
