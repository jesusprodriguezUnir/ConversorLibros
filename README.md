# ConversorLibros

Aplicación personal de escritorio (web local en Windows, sin conexión salvo el envío opcional al Kindle) para gestionar tu biblioteca de EPUBs estilo Calibre, leerlos al instante y convertirlos en audiolibros en español (`es-ES`) con voz Piper y traducción local opcional mediante Ollama.

## Qué incluye hoy

- **Biblioteca estilo Calibre (`ConversorLibros.Web`)**: interfaz web local (ASP.NET Core + React/Vite) de 3 paneles con catálogo SQLite, escaneo recursivo de tu carpeta de EPUBs sin duplicar archivos, importación por arrastrar y soltar, búsqueda/filtros por autor, serie y etiquetas, y edición de metadatos y portada.
- **Lector unificado**: lee cualquier EPUB importado al instante en modo solo texto y, una vez convertido a Opus, disfruta de lectura sincronizada (*read-along*) con resaltado frase a frase, paso automático de página, progreso guardado y marcadores.
- **PDF y Kindle**: importa PDF convirtiéndolos a EPUB, exporta tus libros a PDF (ambos con Calibre, opcional) y envía libros a tu Kindle por correo, uno a uno o la biblioteca completa.
- **Conversor a audiolibro (`ConversorLibros.Core` + Web + CLI)**: normalización de texto en español, síntesis local con Piper (`sherpa-onnx`), caché reanudable por fragmento, traducción local opcional con Ollama y exportación a **Opus** (carpeta por libro) o **M4B**.

> **Nota:** La aplicación MAUI original (`src/ConversorLibros.App`) se mantiene en el repositorio como referencia legada y ya no tiene mantenimiento activo; el host principal es `ConversorLibros.Web`.

## Inicio rápido

```powershell
# Modo desarrollo (arranca backend en :5180 y Vite en :5173 y abre el navegador)
.\dev.ps1

# Modo producción (un único servidor en http://localhost:5180)
cd src/ConversorLibros.Web/ClientApp && npm install && npm run build
cd ../../..
dotnet run --project src/ConversorLibros.Web
```

## Documentación

| Documento | Contenido |
|---|---|
| [`docs/guia-de-uso.md`](docs/guia-de-uso.md) | Instalación, configuración y uso diario (interfaz web y CLI). |
| [`docs/superpowers/specs/2026-11-23-calibre-library-and-reader-design.md`](docs/superpowers/specs/2026-11-23-calibre-library-and-reader-design.md) | Diseño actual de la biblioteca estilo Calibre, lector unificado y fases pendientes. |
| [`docs/plan-libro-a-audiolibro.md`](docs/plan-libro-a-audiolibro.md) | Plan técnico inicial del núcleo .NET y pipeline de conversión. |
| [`docs/plan-original-instinct.md`](docs/plan-original-instinct.md) | Plan original (Python + MP3), conservado solo como referencia histórica. |
