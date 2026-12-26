## ADDED Requirements

### Requirement: Calibre override
The settings MUST accept an optional Calibre folder. When it contains the Calibre tools it MUST be used; otherwise automatic detection MUST be used. The effective path and status MUST be returned by `GET /api/settings`, and a detected path MUST NOT be written to `settings.json`.

#### Scenario: Invalid override
- **GIVEN** a Calibre folder that does not contain the tools and a standard Calibre installation
- **WHEN** settings are read
- **THEN** the effective path is the standard installation and `settings.json` is unchanged

## MODIFIED Requirements

### Requirement: Settings API
`GET /api/settings` MUST return the effective settings. `PUT /api/settings` MUST return 409 with the Spanish message when `OutputRoot` changes while an audiobook conversion, format conversion or Kindle delivery is running or queued. `POST /api/settings/test-ollama` MUST return `connected`, `modelInstalled`, `models` and `message` within 10 seconds and MUST NOT throw to the client when Ollama is unreachable.

#### Scenario: Output root change while converting
- GIVEN an active conversion
- WHEN `OutputRoot` is changed via PUT
- THEN the response is 409 and the setting is unchanged

#### Scenario: Output root change with queued deliveries
- GIVEN a paused Kindle queue with pending books
- WHEN `OutputRoot` is changed via PUT
- THEN the response is 409 and the setting is unchanged

#### Scenario: Ollama unreachable
- GIVEN no Ollama server at the configured URL
- WHEN the connection is tested
- THEN the response reports `connected` false with a message and status 200
