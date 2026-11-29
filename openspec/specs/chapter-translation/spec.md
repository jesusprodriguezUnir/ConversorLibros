# chapter-translation Specification

## Purpose
Optionally translates chapter titles and paragraphs with a local Ollama model before normalization, caching each translated paragraph on disk. Implemented by `OllamaTranslator` and `CachedChapterTranslator` (Core), plus the translation cache wiring in the CLI and Web runner.

## Requirements

### Requirement: Local Ollama translation request
`OllamaTranslator` MUST send a non-streaming `POST {baseUrl}/api/generate` request with `think` disabled, `temperature` 0, `seed` 42 and `num_ctx` 8192. The system prompt MUST name the target language (`es` maps to Spanish (Spain)). A non-success HTTP status, an empty response, or output containing `<think>` MUST raise an error.

#### Scenario: Successful translation
- GIVEN a reachable Ollama server returning a non-empty response without `<think>`
- WHEN a paragraph is translated
- THEN the translated text is returned

#### Scenario: Reasoning leaked into output
- GIVEN a model response containing `<think>`
- WHEN translated
- THEN an error is raised

### Requirement: Translator identity for cache keys
`OllamaTranslator.ModelVersion` MUST be `{model}|{PromptVersion}` with `PromptVersion` equal to `v1`. Changing the prompt or model MUST be accompanied by a `PromptVersion` bump so cached translations are not reused.

#### Scenario: Model identity
- GIVEN a translator configured with model `qwen3:8b`
- WHEN its `ModelVersion` is read
- THEN it is `qwen3:8b|v1`

### Requirement: Paragraph-level translation cache
`CachedChapterTranslator` MUST split chapter text on blank lines, translate the chapter title when it contains letters, copy paragraphs that contain no letters unchanged, and store and reuse each translated paragraph under a SHA-256 key of `{text}|{ModelVersion}|{source}|{target}` (lowercase hex). It MUST report progress as (done, total) paragraphs.

#### Scenario: Cache hit
- GIVEN a paragraph already translated with the same model, source and target
- WHEN the chapter is translated again
- THEN the cached text is used and the translator is not called for that paragraph

#### Scenario: Symbol-only paragraph
- GIVEN a paragraph consisting only of digits and punctuation
- WHEN translated
- THEN it is copied unchanged

### Requirement: Translation is opt-in and language-gated
The pipeline MUST translate only when both a source and a target language are supplied and a translator is configured; supplying only one language, or languages without a translator, MUST raise an error.

#### Scenario: Missing target language
- GIVEN a conversion request with a source language but no target language
- WHEN the pipeline runs
- THEN an `ArgumentException` is raised before any chapter is processed
