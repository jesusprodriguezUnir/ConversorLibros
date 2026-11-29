# library-ui Specification

## Purpose
React UI for the library, conversion and settings screens in the Web host (`ClientApp`). Describes the user-visible behavior implemented in `features/library`, `features/conversion` and `features/settings`. Tests are Vitest files under each feature's `__tests__` folder.

## Requirements

### Requirement: Three-pane library layout
The library page MUST show a facets sidebar (author, series, tag), a catalog in table or cover-grid view, and a detail inspector for the selected book. Selecting a book MUST show its details in the inspector.

#### Scenario: Select a book
- GIVEN a library with several books
- WHEN the user selects one
- THEN the inspector shows that book's details

### Requirement: Metadata editing
The metadata editor modal MUST allow editing book metadata and MUST save through the library API `PATCH` endpoint.

#### Scenario: Save metadata
- GIVEN the edit modal is open with changed fields
- WHEN the user saves
- THEN the changes are sent to `PATCH /api/library/{id}`

### Requirement: Conversion screen
The new conversion page MUST let the user drop an EPUB, inspect its chapters, select chapters, choose speed, format and translation options, and track progress over the conversion SSE stream.

#### Scenario: Chapter selection
- GIVEN an inspected book with chapters
- WHEN the user deselects a chapter
- THEN that chapter is excluded from the conversion request

### Requirement: Settings screen
The settings page MUST show the effective Piper model and ffmpeg status, allow browsing folders through the folder browser modal, and test the Ollama connection with a health badge.

#### Scenario: Ollama health
- GIVEN the settings page is open
- WHEN the connection test runs
- THEN the health badge shows connected or not connected
