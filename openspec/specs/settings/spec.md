# settings Specification

## Purpose
Persists and validates the Web host configuration in `settings.json`, resolves the Piper model and ffmpeg locations, and checks Ollama connectivity. Implemented by `JsonSettingsStore`, `PiperModelLocator`, `SettingsEndpoints` and `WebSettings` / `SettingsResponse` DTOs.

## Requirements

### Requirement: Defaults
When `settings.json` is missing or a key is absent, the settings MUST default to Ollama URL `http://localhost:11434`, Ollama model `qwen3:8b`, speed `1.0`, format `opus`, `DeleteChapterWavsAfterExport` true and `DeleteChunkCacheAfterExport` true.

#### Scenario: Missing file
- GIVEN no `settings.json`
- WHEN settings are read
- THEN the defaults above are returned

### Requirement: Value normalization
Speed MUST be normalized to `1.0` when NaN or not positive, and otherwise clamped to 0.5 to 1.5. Format MUST be `m4b` or `opus`; any other value MUST become `opus`.

#### Scenario: Invalid speed
- GIVEN a stored speed of 0
- WHEN settings are read
- THEN speed is `1.0`

#### Scenario: Unknown format
- GIVEN a format of `mp3`
- WHEN saved
- THEN format is stored as `opus`

### Requirement: Atomic save
Saving MUST write `settings.json.tmp` and then move it over `settings.json`, so a partial write never replaces the file.

#### Scenario: Round trip
- GIVEN delete-after-export flags set to false
- WHEN saved and read back
- THEN both flags are false

### Requirement: Auto-detected model is not persisted
`PiperModelLocator.Resolve` MUST use the configured model directory when valid; otherwise it MUST probe `models/*` folders near the executable and content root, then `%LOCALAPPDATA%\ConversorLibros\models`, taking the first valid candidate in ordinal order. The detected directory MUST be exposed as the effective model directory and MUST NOT be written to `settings.json`.

#### Scenario: Auto-detected model
- GIVEN no configured model directory and a valid `models/voice` folder next to the executable
- WHEN settings are read
- THEN the effective model directory is that folder with `piperAutoDetected` true, and `settings.json` is unchanged

### Requirement: ffmpeg override
When a manual ffmpeg override path exists it MUST be used; otherwise `FfmpegLocator` MUST be used, and when neither finds ffmpeg the status MUST carry a Spanish message suggesting `winget install Gyan.FFmpeg`.

#### Scenario: Override missing on disk
- GIVEN an override path that does not exist
- WHEN ffmpeg is resolved
- THEN the locator is consulted instead

### Requirement: Settings API
`GET /api/settings` MUST return the effective settings. `PUT /api/settings` MUST return 409 with the Spanish message when `OutputRoot` changes while a conversion is running or queued. `POST /api/settings/test-ollama` MUST return `connected`, `modelInstalled`, `models` and `message` within 10 seconds and MUST NOT throw to the client when Ollama is unreachable.

#### Scenario: Output root change while converting
- GIVEN an active conversion
- WHEN `OutputRoot` is changed via PUT
- THEN the response is 409 and the setting is unchanged

#### Scenario: Ollama unreachable
- GIVEN no Ollama server at the configured URL
- WHEN the connection is tested
- THEN the response reports `connected` false with a message and status 200
