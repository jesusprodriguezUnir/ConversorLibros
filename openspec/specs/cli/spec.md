# cli Specification

## Purpose
Command-line entry point for converting an EPUB to audiobook output, including a dry-run mode that only writes normalized text. Implemented by `src/ConversorLibros.Cli/Program.cs`, which composes the Core pipeline manually.

## Requirements

### Requirement: Convert command arguments
The CLI MUST accept `convert <epub>` with `--out` (default `./out`), `--voice` (default `"0"`), `--speed` (default `1.0`), `--model-dir`, `--chapters` (a single index `N` or a range `N-M`), `--format` (`opus` default or `m4b`), `--delete-wav`, `--translate-from`, `--translate-to` (default `es`), `--ollama-url` and `--ollama-model`.

#### Scenario: Defaults
- GIVEN `convert book.epub --model-dir <dir>` with no other flags
- WHEN the command runs
- THEN voice is `0`, speed is `1.0`, format is `opus` and output goes to `./out`

### Requirement: Dry run
With `--dry-run`, the CLI MUST NOT load a model and MUST write `out/dry-run.txt` with the normalized and chunked text, so reading errors can be checked.

#### Scenario: Dry run without model
- GIVEN `--dry-run` and no `--model-dir`
- WHEN the command runs
- THEN `out/dry-run.txt` is written and no model is loaded

### Requirement: Model directory requirement
Outside dry-run mode, `--model-dir` MUST be supplied and MUST contain a Piper `*.onnx` file, `tokens.txt` and `espeak-ng-data/`.

#### Scenario: Missing model directory
- GIVEN a non-dry run without `--model-dir`
- WHEN the command runs
- THEN the command fails with a usage error

### Requirement: Output and cache locations
The CLI MUST store the chunk cache in `<out>/cache` and the translation cache in `<out>/translation-cache`. With `--delete-wav`, chapter WAV files MUST be removed after a successful export.

#### Scenario: Delete WAVs after export
- GIVEN `--delete-wav` and a successful export
- WHEN the command finishes
- THEN the chapter WAV files are removed

### Requirement: Exit behavior without ffmpeg
When ffmpeg is missing, the CLI MUST print a warning, keep the WAV files and exit with code 0.

#### Scenario: ffmpeg missing
- GIVEN no ffmpeg installed
- WHEN a conversion completes
- THEN the warning is printed, the WAV files remain and the exit code is 0
