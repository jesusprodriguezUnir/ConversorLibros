# tts-synthesis-cache Specification

## Purpose
Splits normalized chapter text into timed chunks, synthesizes each chunk with the Piper voice through sherpa-onnx, caches chunk audio by content hash so interrupted runs resume, and assembles one WAV per chapter. Implemented by `SentenceChunker`, `PiperSherpaTtsEngine`, `FileSystemChunkCache`, `WavChapterAssembler` and `BookConversionPipeline` (Core).

## Requirements

### Requirement: Deterministic chunking
`SentenceChunker` MUST split each paragraph into sentences on `.`, `!`, `?` or `…` followed by whitespace and MUST pack sentences into chunks of at most `maxChunkChars` characters (default 350, minimum 50, otherwise `ArgumentOutOfRangeException`). Sentences longer than the limit MUST be split on word boundaries. Each chunk MUST carry a pause: 150 ms after an inner chunk of a paragraph, 300 ms at the end of a paragraph, and 1500 ms at the end of the last paragraph of the chapter.

#### Scenario: Long sentence is split by words
- GIVEN a single sentence longer than the chunk limit
- WHEN chunked
- THEN it is split into several chunks at word boundaries, none exceeding the limit

#### Scenario: Last paragraph pause
- GIVEN a chapter whose final chunk ends its last paragraph
- WHEN chunked
- THEN that chunk's pause is 1500 ms

### Requirement: Content-addressed chunk hash
Each chunk's `ContentHash` MUST be the lowercase SHA-256 hex of `{text}|{voiceId}|{speed:F2}|{modelVersion}` using the invariant culture, so the same text, voice, speed and model always produce the same key. `modelVersion` is the Piper `.onnx` file name without extension when run from the CLI or Web host.

#### Scenario: Same inputs, same hash
- GIVEN identical text, voice, speed and model version
- WHEN chunked twice
- THEN both chunks have the same `ContentHash`

#### Scenario: Speed change invalidates the cache
- GIVEN a speed of 1.0 and then 1.25 for the same text
- WHEN chunked
- THEN the two hashes differ

### Requirement: Resumable chunk cache
`FileSystemChunkCache` MUST store chunk audio as `{hash}.wav` under its cache directory. A lookup MUST be a hit only when the file exists and is longer than 44 bytes. Saves MUST reject data of 44 bytes or less and MUST write through a temporary file before moving it into place. The pipeline MUST synthesize only chunks that miss the cache.

#### Scenario: Resume after interruption
- GIVEN a previous run that cached the first 10 chunks of a chapter
- WHEN the conversion runs again
- THEN only the remaining chunks are synthesized

#### Scenario: Truncated cache file
- GIVEN a cached WAV of 44 bytes or less
- WHEN looked up
- THEN it is treated as a miss

### Requirement: Piper synthesis
`PiperSherpaTtsEngine` MUST validate that the model, `tokens.txt` and `espeak-ng-data` exist at construction, MUST run sherpa-onnx VITS on CPU with `max(1, cores / 2)` threads, MUST map a non-numeric voice id to speaker 0, MUST encode the output as mono 16-bit PCM WAV with samples clamped to range, and MUST raise `InvalidOperationException` when synthesis returns no samples. The sherpa-onnx packages MUST stay pinned to 1.13.8 (see project notes).

#### Scenario: Empty synthesis
- GIVEN synthesis returns zero samples
- WHEN a chunk is synthesized
- THEN an `InvalidOperationException` is raised

### Requirement: Streaming chapter assembly
`WavChapterAssembler` MUST write `chapter_NNN.wav` by streaming the chunk WAVs through a file stream, reusing the first chunk's 44-byte header, inserting silence for each chunk pause (aligned to the block size), and patching the RIFF size (offset 4) and data size (offset 40) at the end. It MUST NOT load the full chapter into memory, and MUST write to a temporary file before moving it into place.

#### Scenario: Pause between chunks
- GIVEN two chunks with a 300 ms pause after the first
- WHEN assembled
- THEN the output contains the second chunk's audio preceded by 300 ms of silence aligned to the block size

### Requirement: Pipeline output
`BookConversionPipeline.ConvertAsync` MUST process the selected chapters in order, emit progress for translating, synthesizing and assembled stages, and return the assembled chapter paths. A chapter with no chunks MUST be skipped. Cancellation MUST be honored between chunks and chapters. Resumability MUST be at chunk level; chapter WAVs are always re-assembled on a rerun.

#### Scenario: Cancellation
- GIVEN a cancellation request during synthesis
- WHEN the pipeline is between chunks
- THEN it stops with an operation-canceled exception and the chunks already cached are kept
