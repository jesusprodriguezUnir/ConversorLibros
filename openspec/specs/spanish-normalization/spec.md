# spanish-normalization Specification

## Purpose
Converts raw chapter text into the Spanish text the TTS engine speaks: spelled-out numbers, expanded abbreviations and Roman numerals, cleaned punctuation, and optional per-book pronunciation overrides. Implemented by `SpanishTextNormalizer` (Core), which is also used for word counts and reader alignment.

## Requirements

### Requirement: Text cleanup before expansion
The normalizer MUST normalize line endings to `\n`, join words hyphenated across a line break, convert guillemets `«»` to straight double quotes, convert em dashes `—` to `, `, and collapse runs of spaces and of blank lines (more than two newlines become two).

#### Scenario: Hyphenated word across a line break
- GIVEN the text `pala-\nbra`
- WHEN normalized
- THEN the result contains `palabra`

#### Scenario: Guillemets become quotes
- GIVEN the text `«Hola»`
- WHEN normalized
- THEN the result is `"Hola"`

### Requirement: Abbreviation expansion
The normalizer MUST expand the abbreviations in its dictionary (including `Sr.`, `Sra.`, `Dr.`, `Dra.`, `pág.`, `cap.`, `etc.`, `aprox.`) to their full Spanish words, matching whole words case-insensitively.

#### Scenario: Titles and page reference
- GIVEN the text `El Sr. García y la Dra. López, pág. 12.`
- WHEN normalized
- THEN `Sr.` becomes `señor` and `Dra.` becomes `doctora`

### Requirement: Roman numerals in headings
The normalizer MUST expand Roman numerals that follow `Capítulo`, `Cap.`, `Parte`, `Libro` or `Tomo` into Spanish cardinal words.

#### Scenario: Chapter heading
- GIVEN the text `Capítulo IV`
- WHEN normalized
- THEN the result is `Capítulo cuatro`

### Requirement: Number and percentage spelling
The normalizer MUST spell out percentages as `<words> por ciento`, decimal numbers written with a comma as `<words> coma <words>`, and integers up to 999,999,999 as Spanish words (including `mil`, `millón` and `millones` forms). Numbers are spelled by `NumberToSpanishWords`.

#### Scenario: Percentage and decimal
- GIVEN the text `25% hasta 3,14 en 1998`
- WHEN normalized
- THEN the result contains `veinticinco por ciento` and `tres coma catorce`, and `1998` is spelled as Spanish words

### Requirement: Pronunciation dictionary
When a pronunciation dictionary is supplied, the normalizer MUST replace each term with its replacement using whole-word boundaries (`\b`), after the built-in rules have run.

#### Scenario: Custom name
- GIVEN the dictionary `{"Kvothe": "Kuoz"}` and the text `Kvothe habló`
- WHEN normalized
- THEN the result is `Kuoz habló`

### Requirement: Dialogue dash handling
A dash at the start of a line MUST be replaced by `, ` as a dialogue marker.

#### Scenario: Line-initial dash
- GIVEN a paragraph starting with `— Hola`
- WHEN normalized
- THEN the paragraph no longer begins with the em dash
