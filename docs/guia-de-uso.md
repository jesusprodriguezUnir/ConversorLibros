# Guía de uso

Cómo instalar los requisitos, abrir la interfaz web local de **ConversorLibros**, organizar tu biblioteca de EPUBs, leer libros y convertirlos en audiolibros para PC o móvil.

---

## 1. Requisitos (una sola vez)

| Requisito | Para qué sirve | Cómo comprobarlo |
|---|---|---|
| Windows 10/11 x64 | El runtime nativo de `sherpa-onnx` es Windows x64 | — |
| .NET 10 SDK | Compilar y ejecutar el backend y la CLI | `dotnet --version` → `10.x` |
| Node.js 20+ y npm | Compilar o ejecutar el frontend React/Vite | `node --version` |
| Modelo de voz Piper | Generar voz en español (`es-ES`) sin conexión | Carpeta `models\vits-piper-es_ES-davefx-medium\` con `.onnx`, `tokens.txt` y `espeak-ng-data\` |
| ffmpeg | Comprimir el audio a Opus o M4B | `ffmpeg -version` |
| Ollama + `qwen3:8b` | *Opcional:* traducir libros que no estén en español | `ollama list` |

### Modelo de voz Piper

Si aún no tienes un modelo en `models\`, descarga y descomprime el modelo por defecto dentro de `models\`:

```text
https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/vits-piper-es_ES-davefx-medium.tar.bz2
```

La aplicación detecta automáticamente modelos válidos en `models\` (junto al ejecutable o en la raíz del proyecto) y en `%LOCALAPPDATA%\ConversorLibros\models`.

### ffmpeg

```powershell
winget install --id Gyan.FFmpeg -e
```

Si PowerShell indica que `winget` no se reconoce, ejecuta la ruta completa:

```powershell
& "$env:LOCALAPPDATA\Microsoft\WindowsApps\winget.exe" install --id Gyan.FFmpeg -e
```

No hace falta añadir `ffmpeg` al `PATH`: la aplicación también lo localiza en la carpeta de paquetes de WinGet.

### Ollama (opcional, solo para traducir)

Instala Ollama, ábrelo y descarga el modelo:

```powershell
ollama pull qwen3:8b
```

---

## 2. Arrancar la aplicación

Desde la raíz del repositorio (`D:\Personal\ConversorLibros`):

### Modo desarrollo (recomendado para uso diario)

```powershell
.\dev.ps1
```

Inicia el backend ASP.NET Core en `http://localhost:5180`, el servidor Vite en `http://localhost:5173` y abre el navegador automáticamente. Usa `.\dev.ps1 -NoBrowser` si no quieres abrir pestaña.

### Modo producción (un único servidor)

```powershell
cd src/ConversorLibros.Web/ClientApp
npm install
npm run build
cd ../../..
dotnet run --project src/ConversorLibros.Web
```

Abre `http://localhost:5180` en el navegador.

---

## 3. Primera configuración (**Ajustes**)

1. **Carpeta del modelo Piper**: si ya está en `models\`, aparecerá detectada automáticamente; si usas otra ubicación, indícala aquí.
2. **Carpeta de salida (`OutputRoot`)**: donde se guardan `library.db`, los audiolibros exportados, las portadas y la caché de lectura/conversión.
   - No se puede cambiar mientras haya una conversión en curso.
3. **ffmpeg**: déjalo vacío para detección automática o indica la ruta a `ffmpeg.exe`.
4. **Ollama** *(solo si vas a traducir)*:
   - Endpoint: `http://localhost:11434`
   - Modelo: `qwen3:8b`
   - Pulsa **Probar conexión** para verificar que el modelo está instalado.
5. Pulsa **Guardar**.

---

## 4. Biblioteca estilo Calibre

La pantalla principal de **Biblioteca** usa un diseño de 3 paneles:

- **Panel izquierdo (Facetas)**: filtros rápidos (*Todos*, *Con audiolibro*, *Solo lectura*, etc.) y listas por **Autores**, **Series** y **Etiquetas**.
- **Panel central (Catálogo)**: búsqueda instantánea, ordenación y vista en **Tabla** o **Grilla de portadas**.
- **Panel derecho (Inspector)**: portada, metadatos completos, progreso de lectura y acciones rápidas (**Leer**, **Convertir**, **Editar metadatos**, **Descargar**, **Abrir carpeta**, **Eliminar**).

### Añadir libros sin duplicarlos

- **Vincular tu carpeta de libros (`BooksRoot`)**: selecciona la carpeta donde guardas tus `.epub` (puede tener subcarpetas por autor o serie). La app la escanea recursivamente y los indexa en SQLite **en su ubicación original**, sin copiarlos ni modificarlos.
- **Añadir / arrastrar EPUBs**: también puedes importar `.epub` directamente desde la interfaz; se copian a `BooksRoot` y se indexan al instante (los duplicados por SHA-256 se omiten).
- **Audiolibros previos**: los audiolibros ya existentes en `OutputRoot` se importan automáticamente al catálogo como libros legados sin mover ni borrar archivos.

---

## 5. Lector unificado (solo texto y *read-along*)

- **Lectura inmediata**: cualquier EPUB importado se puede abrir y leer al instante sin convertirlo primero. Los archivos de lectura se generan bajo demanda la primera vez que abres el libro.
- **Lectura sincronizada (*read-along*)**: en libros convertidos a **Opus**, el lector habilita la barra de audio con resaltado frase a frase y paso automático de páginas y capítulos.
- **Progreso y marcadores**: la posición de lectura y los marcadores con notas se guardan automáticamente por libro.
- **Apariencia**: ajusta tipografía, tamaño, interlineado y tema desde el panel de apariencia.

---

## 6. Convertir un libro a audiolibro

1. Abre la pantalla **Convertir** (o lánzala desde un libro) y selecciona un EPUB sin DRM.
2. **Capítulos**: marca los capítulos que quieras convertir (se muestra estimación de palabras, duración aproximada y detección de preliminares). Puedes previsualizar el texto normalizado antes de convertir.
3. **Traducir** *(opcional)*: activa la traducción e indica el idioma de origen (por ejemplo `en`). El idioma destino es español (`es`).
4. **Velocidad**: `1.00x` es la velocidad normal (queda grabada en el audio; en el móvil siempre puedes volver a ajustarla).
5. **Formato**:
   - **Opus** *(recomendado)*: una carpeta con un `.opus` por capítulo + portada (~7–8 MB/hora) y soporte completo en el lector *read-along*.
   - **M4B**: un único fichero con marcas de capítulo (~4× más tamaño).
6. Pulsa **Empezar**. El progreso se transmite en tiempo real y puedes **Cancelar** sin perder el trabajo ya cacheado.

### Reanudación y tiempos

- Todo lo sintetizado y traducido se guarda en caché (`work/cache/` y `work/translation-cache/`). Si cancelas y relanzas con los mismos ajustes, continúa donde lo dejó.
- La síntesis Piper tarda unos pocos minutos por capítulo; la traducción local con `qwen3:8b` es el paso más lento (varios minutos por capítulo largo).

---

## 7. Escuchar el audiolibro en el móvil (Android)

1. Instala un reproductor compatible con carpetas Opus o M4B, como **Smart AudioBook Player** o **Voice**.
2. Desde el inspector del libro, pulsa **Descargar** (o **Abrir carpeta**) y copia la carpeta del libro (`.opus` + `cover.jpg`) a una carpeta del móvil, por ejemplo `Audiobooks/`.
3. Indica `Audiobooks/` como carpeta raíz en el reproductor.

---

## 8. Línea de comandos (CLI)

La CLI comparte el mismo núcleo (`ConversorLibros.Core`) y es útil para pruebas rápidas o lotes:

```powershell
# Revisar el texto normalizado/traducido sin sintetizar audio
dotnet run --project src/ConversorLibros.Cli -- convert "C:\Libros\libro.epub" --dry-run --chapters 1-3 --out .\out

# Convertir un EPUB en español a Opus
dotnet run --project src/ConversorLibros.Cli -- convert "C:\Libros\libro.epub" --model-dir models\vits-piper-es_ES-davefx-medium --out .\out

# Traducir del inglés y convertir capítulos 1 a 5 a M4B borrando WAV intermedios
dotnet run --project src/ConversorLibros.Cli -- convert "C:\Libros\book.epub" --translate-from en --model-dir models\vits-piper-es_ES-davefx-medium --chapters 1-5 --format m4b --delete-wav --out .\out
```

| Opción | Significado |
|---|---|
| `--model-dir <carpeta>` | Carpeta del modelo Piper (obligatoria salvo con `--dry-run`) |
| `--out <carpeta>` | Carpeta de salida y caché (por defecto `.\out`) |
| `--chapters <rango>` | Capítulos a convertir: `5` o `1-3` |
| `--voice <id>` | ID numérico de hablante en Piper (por defecto `0`) |
| `--speed <n>` | Velocidad de síntesis (por defecto `1.0`) |
| `--format <opus\|m4b>` | Formato de salida (por defecto `opus`) |
| `--delete-wav` | Borra los WAV intermedios tras exportar (conserva la caché) |
| `--translate-from <idioma>` | Activa la traducción local desde ese idioma, p. ej. `en` |
| `--translate-to <idioma>` | Idioma destino (por defecto `es`) |
| `--ollama-url <url>` | URL de Ollama (por defecto `http://localhost:11434`) |
| `--ollama-model <modelo>` | Modelo de Ollama (por defecto `qwen3:8b`) |
| `--dry-run` | Escribe `dry-run.txt` con el texto normalizado y fragmentado, sin audio |

> **App MAUI legada (`ConversorLibros.App`):** sigue compilando con `dotnet build src/ConversorLibros.App -f net10.0-windows10.0.19041.0`, pero está archivada y no recibe las novedades de biblioteca ni lector.

---

## 9. Problemas frecuentes

| Síntoma | Causa y solución |
|---|---|
| "No se encontró ffmpeg" | Instálalo con `winget install --id Gyan.FFmpeg -e` o indica la ruta exacta en **Ajustes**. Los WAV de capítulo se conservan en `work/`. |
| "Modelo Piper no válido" | Comprueba que la carpeta contiene un `.onnx`, `tokens.txt` y `espeak-ng-data\`. |
| "Probar conexión" con Ollama falla | Asegúrate de que Ollama está ejecutándose y que descargaste el modelo (`ollama pull qwen3:8b`). |
| La traducción deja frases sin traducir | Puede ocurrir con modelos locales pequeños. Usa `--dry-run` en la CLI para inspeccionar antes de sintetizar. |
| El EPUB no se importa o no abre | Verifica que el archivo no tiene DRM. |
| No me deja cambiar `OutputRoot` | Hay una conversión en curso o pendiente; cancélala o espera a que termine. |
| La carpeta `work/` ocupa mucho espacio | Los `chapter_NNN.wav` y `cache/` se pueden borrar cuando el libro ya está exportado; si los borras, una reconversión empezará de cero. |
