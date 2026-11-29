# conversion-jobs Specification

## Purpose
Runs one audiobook conversion at a time in the Web host, exposes its state over HTTP and Server-Sent Events, and maps each job onto the Core pipeline and the library. Implemented by `ConversionJobManager`, `ConversionRunner` (`CoreConversionRunner`), `ReaderDataPublisher`, `IntermediateFileCleaner` and `ConversionEndpoints`.

## Requirements

### Requirement: Single active job
The Web host MUST run at most one conversion job at a time. Starting a job while one is running MUST return 409 with the message "Ya hay una conversión en curso.".

#### Scenario: Second start while running
- GIVEN a conversion is running
- WHEN `POST /api/conversions` is called
- THEN the response is 409

### Requirement: Start request validation
`POST /api/conversions` MUST return 400 when the upload id is unknown or no chapters are selected. On success it MUST return 202 Accepted with the job snapshot. Speed MUST be clamped to the range 0.5 to 1.5. The source language MUST be the trimmed source language (default `en`) when translation is enabled, and null otherwise.

#### Scenario: Unknown upload
- GIVEN an upload id that does not exist
- WHEN a conversion is started
- THEN the response is 400

#### Scenario: Speed out of range
- GIVEN a requested speed of 3.0
- WHEN the job is created
- THEN the speed used is 1.5

### Requirement: Job state and events
The job state MUST be one of `idle`, `running`, `completed`, `cancelled` or `error`. `GET /api/conversions/current` MUST return the current snapshot. `GET /api/conversions/events` MUST send an initial `snapshot` event and then stream `progress`, `completed`, `cancelled` and `error` events. `POST /api/conversions/cancel` MUST return 202 and request cancellation.

#### Scenario: Subscriber joins mid-run
- GIVEN a running job
- WHEN a client connects to the events stream
- THEN the first event is `snapshot` with the current state

#### Scenario: Cancel
- GIVEN a running job
- WHEN cancel is requested
- THEN the response is 202 and the job ends as `cancelled`

### Requirement: Model and layout resolution
The runner MUST resolve the Piper model through `PiperModelLocator`, failing with `Modelo Piper no válido en Ajustes: ...` when no valid model exists. The voice MUST be `0` and the target language `es`. Pipeline output MUST go to the book work folder, and M4B output MUST be written into the book folder while Opus output goes to the output root.

#### Scenario: No valid model
- GIVEN no configured or auto-detected valid Piper model
- WHEN a conversion starts
- THEN the job fails with the Spanish model error

### Requirement: Reader data publication
After an Opus export, the runner MUST publish reader sidecar data for every exported chapter. When publication yields fewer chapters than expected or fails, the job MUST still succeed with the warning `Audiolibro creado, pero no se pudieron generar los datos de lectura.`. M4B jobs MUST NOT publish reader data.

#### Scenario: Reader data incomplete
- GIVEN an Opus export where only some chapters produce reader data
- WHEN publication finishes
- THEN the job completes with the reader-data warning

### Requirement: Cleanup after success only
`IntermediateFileCleaner` MUST run only after a successful export. It MUST delete chapter WAVs when `DeleteChapterWavsAfterExport` is enabled and the chunk cache when `DeleteChunkCacheAfterExport` is enabled, and MUST remove the work folder when it is then empty. It MUST NOT delete the final audio, the cover, `reader/` or `translation-cache`. Locked files and I/O errors MUST be skipped without failing the job.

#### Scenario: Failed conversion keeps intermediates
- GIVEN a conversion that fails during synthesis
- WHEN the job ends
- THEN no cleanup runs and the chunk cache is kept

#### Scenario: Translation cache survives cleanup
- GIVEN a translation cache exists in the work folder
- WHEN cleanup runs after success
- THEN the translation cache is kept and the work folder is not removed

### Requirement: Missing ffmpeg is a warning
When ffmpeg is missing, the job MUST complete with a warning result and keep the WAV files rather than failing.

#### Scenario: ffmpeg not installed
- GIVEN no ffmpeg
- WHEN the export step runs
- THEN the job returns a warning and the chapter WAVs remain
