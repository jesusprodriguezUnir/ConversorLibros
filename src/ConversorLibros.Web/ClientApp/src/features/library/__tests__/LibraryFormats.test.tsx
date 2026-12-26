import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CatalogBookDto, FormatJobDto, ImportBookResultDto } from "../../../shared/api/types";
import { ToastProvider } from "../../../shared/components/Toast";
import { FakeEventSource } from "../../../test/fakeEventSource";
import { LibraryPage } from "../LibraryPage";

const calibreHint = "Calibre no encontrado. Instálalo con 'winget install calibre.calibre' o indica su carpeta.";

function book(id: string, title: string, overrides: Partial<CatalogBookDto> = {}): CatalogBookDto {
  return {
    id,
    title,
    author: "Autor",
    series: null,
    seriesIndex: null,
    publisher: null,
    publishedDate: null,
    isbn: null,
    description: null,
    language: "es",
    tags: [],
    epubPath: `D:\\Libros\\${title}.epub`,
    hasEpub: true,
    hasCover: false,
    coverUrl: null,
    hasReader: true,
    audioStatus: "none",
    audioFormat: null,
    audioDurationSeconds: null,
    chapterCount: 3,
    readingChapter: null,
    readingPercent: 0,
    lastReadAt: null,
    isLegacy: false,
    createdAt: "2026-01-01T00:00:00Z",
    ...overrides,
  };
}

function job(overrides: Partial<FormatJobDto> = {}): FormatJobDto {
  return {
    id: "job-1",
    kind: "pdf-import",
    fileName: "novela.pdf",
    bookId: null,
    title: null,
    status: "running",
    warning: null,
    error: null,
    createdAt: "2026-01-01T00:00:00Z",
    ...overrides,
  };
}

describe("LibraryPage formats", () => {
  let books: CatalogBookDto[];
  let calibreFound: boolean;
  let importResults: ImportBookResultDto[];
  let fetchMock: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    books = [book("book-1", "Dune")];
    calibreFound = true;
    importResults = [];
    sessionStorage.clear();
    FakeEventSource.instances = [];
    fetchMock = vi.fn().mockImplementation((url: string) => {
      const body = () => {
        if (url.startsWith("/api/library/catalog")) {
          return {
            items: books,
            totalCount: books.length,
            facets: {
              counts: { all: books.length, withAudio: 0, textOnly: books.length, converting: 0 },
              authors: [],
              series: [],
              tags: [],
            },
            booksRoot: "D:\\Libros",
            outputRoot: "D:\\Audiolibros",
          };
        }
        if (url === "/api/settings") {
          return { calibre: { found: calibreFound, resolvedPath: null, message: calibreFound ? "Usando: C:\\Calibre2" : calibreHint } };
        }
        if (url === "/api/library/import") return { results: importResults };
        return job();
      };
      return Promise.resolve({ ok: true, status: 200, json: async () => body() });
    });
    vi.stubGlobal("fetch", fetchMock);
    vi.stubGlobal("EventSource", FakeEventSource);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  async function renderPage() {
    const view = render(
      <MemoryRouter>
        <ToastProvider>
          <LibraryPage />
        </ToastProvider>
      </MemoryRouter>
    );
    await screen.findByRole("heading", { name: "Dune" });
    return view;
  }

  function emitJobs(...jobs: FormatJobDto[]) {
    act(() => FakeEventSource.instances[0].emit("jobs", jobs));
  }

  function fileInput(container: HTMLElement) {
    return container.querySelector<HTMLInputElement>('input[type="file"]')!;
  }

  it("imports PDFs and reports that they are being converted", async () => {
    importResults = [
      { fileName: "novela.pdf", status: "queued", bookId: null, title: null, reason: null, jobId: "job-1" },
    ];
    const { container } = await renderPage();

    await userEvent.upload(fileInput(container), new File(["%PDF"], "novela.pdf", { type: "application/pdf" }));

    expect(await screen.findByText(/1 PDF en conversión/)).toBeInTheDocument();
    const [, options] = fetchMock.mock.calls.find(([url]) => url === "/api/library/import")!;
    expect((options.body as FormData).getAll("files")).toHaveLength(1);
  });

  it("explains how to install Calibre when a PDF cannot be imported", async () => {
    importResults = [
      { fileName: "novela.pdf", status: "error", bookId: null, title: null, reason: calibreHint, jobId: null },
    ];
    const { container } = await renderPage();

    await userEvent.upload(fileInput(container), new File(["%PDF"], "novela.pdf", { type: "application/pdf" }));

    expect(await screen.findByText(/winget install calibre\.calibre/)).toBeInTheDocument();
  });

  it("adds the converted book to the catalog without reloading the page", async () => {
    await renderPage();
    emitJobs(job());
    expect(within(screen.getByRole("region", { name: /conversiones de formato/i })).getByText("novela.pdf")).toBeInTheDocument();

    books = [...books, book("book-2", "Novela")];
    emitJobs(job({ status: "completed", bookId: "book-2", title: "Novela" }));

    expect(await screen.findByText("Novela")).toBeInTheDocument();
    expect(screen.queryByRole("region", { name: /conversiones de formato/i })).not.toBeInTheDocument();
  });

  it("notices a job that finished between two events, but not the ones finished before opening the page", async () => {
    await renderPage();
    const catalogLoads = () => fetchMock.mock.calls.filter(([url]) => url.startsWith("/api/library/catalog")).length;
    const initialLoads = catalogLoads();

    const old = job({ id: "old", status: "completed", bookId: "book-1", title: "Dune" });
    emitJobs(old);
    expect(catalogLoads()).toBe(initialLoads);

    emitJobs(old, job({ id: "new", status: "completed", bookId: "book-1", title: "Dune" }));
    await waitFor(() => expect(catalogLoads()).toBe(initialLoads + 1));
  });

  it("shows warnings and errors until they are dismissed", async () => {
    const jobs = [
      job({ id: "a", status: "error", error: "El PDF parece escaneado." }),
      job({ id: "b", fileName: "otro.pdf", status: "completed", title: "Otro", warning: "No se detectaron capítulos." }),
    ];
    const { unmount } = await renderPage();
    emitJobs(...jobs);

    expect(screen.getByText("El PDF parece escaneado.")).toBeInTheDocument();
    expect(screen.getByText("No se detectaron capítulos.")).toBeInTheDocument();

    await userEvent.click(screen.getByRole("button", { name: "Descartar novela.pdf" }));
    expect(screen.queryByText("El PDF parece escaneado.")).not.toBeInTheDocument();

    // The server still lists the job, so a dismissal has to survive leaving the page.
    unmount();
    FakeEventSource.instances = [];
    await renderPage();
    emitJobs(...jobs);
    expect(screen.queryByText("El PDF parece escaneado.")).not.toBeInTheDocument();
    expect(screen.getByText("No se detectaron capítulos.")).toBeInTheDocument();
  });

  it("cancels a pending conversion", async () => {
    await renderPage();
    emitJobs(job());

    await userEvent.click(screen.getByRole("button", { name: "Cancelar novela.pdf" }));

    expect(fetchMock).toHaveBeenCalledWith("/api/formats/jobs/job-1/cancel", { method: "POST" });
  });

  it("exports the selected book and offers the download when it is ready", async () => {
    await renderPage();
    emitJobs();
    expect(screen.queryByRole("link", { name: /descargar pdf/i })).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole("button", { name: /exportar pdf/i }));
    expect(fetchMock).toHaveBeenCalledWith("/api/library/book-1/formats/pdf", { method: "POST" });

    const exportJob = job({ kind: "pdf-export", fileName: "Dune.epub", bookId: "book-1" });
    emitJobs(exportJob);
    expect(screen.getByRole("button", { name: /exportando pdf/i })).toBeDisabled();

    emitJobs({ ...exportJob, status: "completed", title: "Dune" });
    expect(screen.getByRole("link", { name: /descargar pdf/i })).toHaveAttribute(
      "href",
      "/api/library/book-1/formats/pdf"
    );
    expect(screen.getByRole("button", { name: /exportar pdf/i })).toBeEnabled();
  });

  it("disables the export with the install suggestion when Calibre is missing", async () => {
    calibreFound = false;
    await renderPage();

    expect(await screen.findByText(calibreHint)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /exportar pdf/i })).toBeDisabled();
  });

  it("does not offer the export for books without EPUB", async () => {
    books = [book("book-1", "Dune", { hasEpub: false, epubPath: null })];
    await renderPage();

    expect(screen.queryByRole("button", { name: /exportar pdf/i })).not.toBeInTheDocument();
  });
});
