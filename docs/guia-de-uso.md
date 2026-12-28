# Guía de uso

Cómo instalar los requisitos, abrir la interfaz web local de **ConversorLibros**, organizar tu biblioteca de EPUBs, leer libros y convertirlos en audiolibros para PC o móvil.

---

## 1. Requisitos (una sola vez)

| Requisito | Para qué sirve | Cómo comprobarlo |
|---|---|---|
| Windows 10/11 x64 | El runtime nativo de `sherpa-onnx` es Windows x64 | — |
| .NET 10 SDK | Compilar y ejecutar el backend y la CLI | `dotnet --version` → `10.x` |
| Node.js 24 (24.15 o posterior) y npm | Compilar o ejecutar el frontend React/Vite | `node --version` |
| Modelo de voz Piper | Generar voz en español (`es-ES`) sin conexión | Carpeta `models\vits-piper-es_ES-davefx-medium\` con `.onnx`, `tokens.txt` y `espeak-ng-data\` |
| ffmpeg | Comprimir el audio a Opus o M4B | `ffmpeg -version` |
| Calibre | *Opcional:* importar y exportar PDF, y corregir el título y el autor de los libros que envías al Kindle | **Ajustes** → *Conversión de formatos (Calibre)* |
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

### Calibre (opcional, para PDF y Kindle)

```powershell
winget install calibre.calibre
```

La aplicación lo detecta automáticamente. Si lo tienes en otra ubicación, indica su carpeta en **Ajustes**.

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
5. **Calibre** *(solo para PDF)*: déjalo vacío para detección automática o indica su carpeta.
6. Pulsa **Guardar cambios**.

El envío al Kindle se configura y se guarda aparte, en su propia sección (ver el apartado 8).

---

## 4. Biblioteca estilo Calibre

La pantalla principal de **Biblioteca** usa un diseño de 3 paneles:

- **Panel izquierdo (Facetas)**: filtros rápidos (*Todos*, *Con audiolibro*, *Solo lectura*, etc.) y listas por **Autores**, **Series** y **Etiquetas**.
- **Panel central (Catálogo)**: búsqueda instantánea, ordenación y vista en **Tabla** o **Grilla de portadas**.
- **Panel derecho (Inspector)**: portada, metadatos completos, progreso de lectura y acciones rápidas (**Leer**, **Convertir**, **Editar metadatos**, **Descargar**, **Abrir carpeta**, **Eliminar**).

### Añadir libros sin duplicarlos

- **Vincular tu carpeta de libros (`BooksRoot`)**: selecciona la carpeta donde guardas tus `.epub` (puede tener subcarpetas por autor o serie). La app la escanea recursivamente y los indexa en SQLite **en su ubicación original**, sin copiarlos ni modificarlos.
- **Añadir / arrastrar EPUBs**: también puedes importar `.epub` directamente desde la interfaz; se copian a `BooksRoot` y se indexan al instante (los duplicados por SHA-256 se omiten).
- **Añadir PDF**: también puedes importar `.pdf` si tienes Calibre (ver el apartado 7).
- **Audiolibros previos**: los audiolibros ya existentes en `OutputRoot` se importan automáticamente al catálogo como libros legados sin mover ni borrar archivos.

### Copias de seguridad del catálogo

La aplicación copia `library.db` una vez al día, la primera vez que la usas, en `.library-backups\` dentro de la carpeta de salida. Conserva las 14 últimas copias diarias. También guarda una copia `library-vN-<fecha>.db` antes de actualizar el formato de la base de datos; esas no se borran.

Las copias incluyen los metadatos, las etiquetas y el historial de envíos al Kindle. No incluyen los libros, los audios ni los marcadores. Están en el mismo disco, así que copia también la carpeta a otro sitio si quieres protegerte de una avería.

Para restaurar una copia:

1. Cierra la aplicación.
2. En la carpeta de salida, mueve a otro sitio `library.db` y, si existen, `library.db-wal` y `library.db-shm`.
3. Copia el archivo elegido de `.library-backups\` a la carpeta de salida con el nombre `library.db`.
4. Abre la aplicación.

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

## 7. PDF (con Calibre)

- **Importar**: añade un `.pdf` como cualquier otro libro. Se convierte a EPUB en segundo plano y aparece en la biblioteca al terminar. El PDF original no se conserva en la aplicación.
- **Exportar**: en el inspector, pulsa **Exportar PDF** y, cuando termine, **Descargar PDF**.
- **Limitaciones**: los PDF escaneados (solo imágenes) se rechazan. Los que tienen varias columnas, tablas o fórmulas pueden quedar mal. Si la aplicación avisa de que no detectó capítulos, revisa el libro en el lector antes de convertirlo a audio.

---

## 8. Enviar libros al Kindle

### Configuración (una sola vez)

1. En Amazon, abre **Gestionar contenido y dispositivos** → **Preferencias** → **Configuración de documentos personales**. Los nombres pueden variar.
2. Copia la dirección de tu Kindle, que termina en `@kindle.com`.
3. Añade tu dirección de correo a la lista de direcciones autorizadas. Sin este paso, Amazon rechaza los libros.
4. En **Ajustes** → **Envío al Kindle**, rellena las dos direcciones y los datos SMTP de tu correo. Algunos proveedores, como Gmail, exigen una contraseña de aplicación. La contraseña se guarda cifrada en tu equipo.
5. Pulsa **Guardar Kindle** y después **Comprobar correo**, que prueba la conexión sin enviar nada.

### Enviar

- **Un libro**: **Enviar al Kindle** en el inspector. Si ya se envió, el botón pasa a ser **Reenviar al Kindle**.
- **Varios**: marca las casillas en la tabla o en las portadas y pulsa **Enviar selección al Kindle**.
- **Todos**: **Enviar biblioteca al Kindle**. Los libros ya enviados a ese Kindle se omiten.

Al enviar varios libros o la biblioteca, primero verás cuántos se envían y cuántos se omiten. Empieza con un solo libro para comprobar que llega bien.

### Qué significa cada estado

- **Enviado a Amazon**: tu servidor de correo aceptó el mensaje. No garantiza que el libro haya llegado: Amazon lo procesa después y avisa de los rechazos por correo.
- **Demasiado grande**: el libro supera el límite de tu correo o el de Amazon.
- **Cola en pausa**: ocurre si falla la conexión, si se rechaza la contraseña, si se agota el cupo de envíos o si reinicias la aplicación. Ningún libro en cola se pierde; pulsa **Reanudar** para seguir.
- **Fallido por una interrupción**: el libro pudo llegar. Compruébalo en el Kindle antes de reenviarlo.

---

## 9. Escuchar el audiolibro en el móvil (Android)

1. Instala un reproductor compatible con carpetas Opus o M4B, como **Smart AudioBook Player** o **Voice**.
2. Desde el inspector del libro, pulsa **Descargar** (o **Abrir carpeta**) y copia la carpeta del libro (`.opus` + `cover.jpg`) a una carpeta del móvil, por ejemplo `Audiobooks/`.
3. Indica `Audiobooks/` como carpeta raíz en el reproductor.

---

## 10. Línea de comandos (CLI)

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

## 11. Problemas frecuentes

| Síntoma | Causa y solución |
|---|---|
| "No se encontró ffmpeg" | Instálalo con `winget install --id Gyan.FFmpeg -e` o indica la ruta exacta en **Ajustes**. Los WAV de capítulo se conservan en `work/`. |
| "Modelo Piper no válido" | Comprueba que la carpeta contiene un `.onnx`, `tokens.txt` y `espeak-ng-data\`. |
| "Probar conexión" con Ollama falla | Asegúrate de que Ollama está ejecutándose y que descargaste el modelo (`ollama pull qwen3:8b`). |
| La traducción deja frases sin traducir | Puede ocurrir con modelos locales pequeños. Usa `--dry-run` en la CLI para inspeccionar antes de sintetizar. |
| El EPUB no se importa o no abre | Verifica que el archivo no tiene DRM. |
| No me deja cambiar `OutputRoot` | Hay una conversión o un envío al Kindle en curso o pendiente; cancélalo o espera a que termine. |
| No puedo importar ni exportar PDF | Falta Calibre: instálalo con `winget install calibre.calibre` o indica su carpeta en **Ajustes**. |
| El libro figura como enviado, pero no llega al Kindle | Comprueba que tu dirección está autorizada en Amazon y busca un aviso de rechazo en tu correo. |
| La carpeta `work/` ocupa mucho espacio | Los `chapter_NNN.wav` y `cache/` se pueden borrar cuando el libro ya está exportado; si los borras, una reconversión empezará de cero. |
