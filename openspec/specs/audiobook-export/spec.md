# audiobook-export Specification

## Purpose
Packages chapter WAV files into the final audiobook: one Opus file per chapter in a folder (default), or a single M4B with chapter markers. Also covers ffmpeg discovery, output file naming and chapter title resolution. Implemented by `OpusFolderExporter`, `M4bExporter`, `FfmpegLocator`, `FfmpegCommands`, `FfmpegProcess`, `AudiobookFileNames` and `AudiobookChapterResolver` (Core).

## Requirements

### Requirement: Opus folder output
`OpusFolderExporter` MUST write `<out>/<sanitized title>/NNN - <chapter title>.opus` for each chapter, encoded as 16 kbps mono Opus in an Ogg container with `-application voip` and Vorbis tags, and MUST copy the EPUB cover as `cover.png` or `cover.jpg` when one is available. Each Opus file MUST be encoded to a `.partial` file and then moved into place.

#### Scenario: Chapter files are numbered
- GIVEN three chapters titled "Uno", "Dos" and "Tres"
- WHEN exported as Opus
- THEN the files are `001 - Uno.opus`, `002 - Dos.opus` and `003 - Tres.opus` inside the book folder

#### Scenario: Atomic per-file write
- GIVEN an Opus encode that completes successfully
- WHEN the file is finalized
- THEN the `.partial` file no longer exists and the final `.opus` file is present

### Requirement: M4B output
`M4bExporter` MUST write a single `<out>/<sanitized title>.m4b` encoded as AAC 64 kbps mono, MUST build chapter markers from an ffmetadata file, MUST attach the cover as an attached picture when one is supplied, and MUST work in a temporary directory that is removed after export. At least one chapter is required.

#### Scenario: Chapter markers
- GIVEN two chapters with known durations
- WHEN exported as M4B
- THEN the ffmetadata file contains one chapter entry per chapter with its title

#### Scenario: No chapters
- GIVEN an empty chapter list
- WHEN M4B export is requested
- THEN an `ArgumentException` is raised

### Requirement: ffmpeg discovery
`FfmpegLocator.Locate()` MUST resolve ffmpeg in this order: the `PATH`, then WinGet packages matching `Gyan.FFmpeg*\*\bin\ffmpeg.exe`, then the WinGet `Links` folder. Discovery MUST be hermetic: `PATH` and `LOCALAPPDATA` are parameters. When ffmpeg is not found, the export MUST NOT fail the conversion; the CLI prints a warning, keeps the WAV files and exits 0, and the Web runner returns a warning result.

#### Scenario: ffmpeg in PATH
- GIVEN ffmpeg is on the supplied `PATH`
- WHEN located
- THEN that path is returned before any WinGet location

#### Scenario: ffmpeg missing
- GIVEN no ffmpeg on `PATH`, WinGet packages or the Links folder
- WHEN an M4B export or Opus encode needs ffmpeg
- THEN the chapter WAV files are kept and a warning is reported

### Requirement: Safe process invocation
ffmpeg MUST be started with `ProcessStartInfo.ArgumentList`, never a concatenated argument string. A `Win32Exception` when starting the process MUST be reported as `FfmpegNotFoundException`.

#### Scenario: Missing executable
- GIVEN the ffmpeg path does not start
- WHEN a process is launched
- THEN `FfmpegNotFoundException` is raised

### Requirement: Output file naming
`AudiobookFileNames` MUST sanitize Windows-invalid characters, cap each component at 120 characters, prefix Windows reserved device names (such as `CON`) with `_`, and fall back to `Audiolibro` when nothing remains.

#### Scenario: Reserved name
- GIVEN a chapter title of `CON`
- WHEN its file name is built
- THEN the name is prefixed with `_`

#### Scenario: Empty title
- GIVEN a title that sanitizes to an empty string
- WHEN the folder name is built
- THEN the folder is named `Audiolibro`

### Requirement: Chapter title resolution
`AudiobookChapterResolver` MUST map each chapter WAV to its title, using the translated title when the translation cache has one for the chapter.

#### Scenario: Translated title
- GIVEN a chapter with a cached translated title
- WHEN titles are resolved for a translated run
- THEN the translated title is used
