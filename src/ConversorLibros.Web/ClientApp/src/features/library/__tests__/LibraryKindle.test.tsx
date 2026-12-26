import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes, useLocation } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CatalogBookDto, KindleDeliveryDto, KindleQueueDto } from "../../../shared/api/types";
import { ToastProvider } from "../../../shared/components/Toast";
import { FakeEventSource } from "../../../test/fakeEventSource";
import { LibraryPage } from "../LibraryPage";

function book(id: string, title: string): CatalogBookDto {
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
  };
}

function delivery(bookId: string, status: KindleDeliveryDto["status"], error: string | null = null): KindleDeliveryDto {
  return { id: `${bookId}-${status}`, bookId, title: bookId, status, error, createdAt: "2026-01-01T00:00:00Z", finishedAt: null };
}

function Location() {
  const { pathname, hash } = useLocation();
  return <p>{pathname + hash}</p>;
}

describe("LibraryPage Kindle delivery", () => {
  const books = [book("b1", "Dune"), book("b2", "Emma"), book("b3", "Ulises")];
  let isConfigured: boolean;
  let requests: Record<string, unknown>[];
  let fetchMock: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    isConfigured = true;
    requests = [];
    FakeEventSource.instances = [];
    fetchMock = vi.fn().mockImplementation((url: string, options?: RequestInit) => {
      const body = () => {
        if (url.startsWith("/api/library/catalog")) {
          const q = new URL(url, "http://localhost").searchParams.get("q");
          const items = books.filter((b) => !q || b.title.includes(q));
          return {
            items,
            totalCount: items.length,
            facets: { counts: { all: 3, withAudio: 0, textOnly: 3, converting: 0 }, authors: [], series: [], tags: [] },
            booksRoot: "D:\\Libros",
            outputRoot: "D:\\Audiolibros",
          };
        }
        if (url === "/api/kindle/settings") return { isConfigured };
        if (url === "/api/kindle/deliveries") {
          requests.push(JSON.parse(options!.body as string));
          return { queued: 2, alreadySent: 1, alreadyQueued: 0, noEpub: 4 };
        }
        if (url.startsWith("/api/kindle/deliveries/")) return { state: "idle", pauseReason: null, deliveries: [] };
        return {};
      };
      return Promise.resolve({ ok: true, status: 200, json: async () => body() });
    });
    vi.stubGlobal("fetch", fetchMock);
    vi.stubGlobal("EventSource", FakeEventSource);
  });

  afterEach(() => vi.unstubAllGlobals());

  async function renderPage() {
    render(
      <MemoryRouter initialEntries={["/biblioteca"]}>
        <ToastProvider>
          <Routes>
            <Route path="/biblioteca" element={<LibraryPage />} />
            <Route path="/ajustes" element={<Location />} />
          </Routes>
        </ToastProvider>
      </MemoryRouter>
    );
    await screen.findByRole("heading", { name: "Dune" });
  }

  function emitQueue(state: KindleQueueDto["state"], deliveries: KindleDeliveryDto[], pauseReason: string | null = null) {
    const source = FakeEventSource.instances.find((s) => s.url === "/api/kindle/deliveries/events")!;
    act(() => source.emit("deliveries", { state, pauseReason, deliveries }));
  }

  const click = (name: string | RegExp) => userEvent.click(screen.getByRole("button", { name }));
  const checkbox = (title: string) => screen.getByRole("checkbox", { name: `Seleccionar ${title}` });

  it.each(["Vista tabla", "Vista portadas"])("selects books without changing the inspector (%s)", async (view) => {
    await renderPage();
    await click(view);

    await userEvent.click(checkbox("Emma"));
    await userEvent.click(checkbox("Ulises"));

    expect(screen.getByText("2 seleccionados")).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Dune" })).toBeInTheDocument();

    await click("Limpiar selección");
    expect(checkbox("Emma")).not.toBeChecked();
    expect(screen.queryByText(/seleccionados?$/)).not.toBeInTheDocument();
  });

  it("selects only the books in the current filter and never keeps hidden ones", async () => {
    await renderPage();
    await userEvent.click(checkbox("Dune"));

    await userEvent.type(screen.getByPlaceholderText(/buscar por título/i), "Emma");
    await waitFor(() => expect(screen.queryByRole("checkbox", { name: "Seleccionar Dune" })).not.toBeInTheDocument());
    expect(screen.queryByText("1 seleccionado")).not.toBeInTheDocument();

    await click("Seleccionar todos");
    expect(screen.getByText("1 seleccionado")).toBeInTheDocument();
    expect(checkbox("Emma")).toBeChecked();
  });

  it("confirms how many books are sent and skipped before sending the whole library", async () => {
    await renderPage();

    await click("Enviar biblioteca al Kindle");
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getByText("Se enviarán 2 libros.")).toBeInTheDocument();
    expect(within(dialog).getByText("Se omitirán 5: 1 ya enviado, 4 sin EPUB.")).toBeInTheDocument();
    expect(requests).toEqual([{ all: true, dryRun: true }]);

    await userEvent.click(within(dialog).getByRole("button", { name: "Enviar" }));
    await waitFor(() => expect(requests).toEqual([{ all: true, dryRun: true }, { all: true }]));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("sends nothing when the confirmation is dismissed", async () => {
    await renderPage();
    await userEvent.click(checkbox("Emma"));
    await userEvent.click(checkbox("Ulises"));

    await click("Enviar selección al Kindle");
    const dialog = await screen.findByRole("dialog");
    await userEvent.click(within(dialog).getByRole("button", { name: "Cancelar" }));

    expect(requests).toEqual([{ bookIds: ["b2", "b3"], dryRun: true }]);
  });

  it("sends the inspected book, and resends it when it was already sent", async () => {
    await renderPage();
    await click("Enviar al Kindle");
    await waitFor(() => expect(requests).toEqual([{ bookIds: ["b1"], resend: false }]));

    emitQueue("sending", [delivery("b1", "sending")]);
    expect(screen.getByRole("button", { name: "Enviar al Kindle" })).toBeDisabled();

    emitQueue("idle", [delivery("b1", "sent")]);
    await click("Reenviar al Kindle");
    await waitFor(() => expect(requests[1]).toEqual({ bookIds: ["b1"], resend: true }));
  });

  it("leads to the Kindle settings when it is not configured", async () => {
    isConfigured = false;
    await renderPage();

    await click("Enviar al Kindle");

    expect(await screen.findByText("/ajustes#kindle")).toBeInTheDocument();
    expect(requests).toEqual([]);
  });

  it("shows the latest delivery state of each book, with the reason of a failure", async () => {
    await renderPage();
    emitQueue("idle", [
      delivery("b1", "sent"),
      delivery("b1", "failed", "El servidor rechazó el mensaje."),
      delivery("b2", "sent"),
    ]);

    const row = (title: string) => within(checkbox(title).closest("tr")!);
    expect(row("Dune").getByText("Fallido")).toBeInTheDocument();
    expect(row("Emma").getByText("Enviado a Amazon")).toBeInTheDocument();
    expect(screen.getByText("El servidor rechazó el mensaje.")).toBeInTheDocument();

    await click("Vista portadas");
    expect(screen.getByText("Enviado a Amazon")).toBeInTheDocument();
  });

  it("shows the queue progress and lets the user cancel or resume it", async () => {
    await renderPage();
    emitQueue("sending", [delivery("b1", "sending"), delivery("b2", "queued"), delivery("b3", "queued")]);

    const panel = () => within(screen.getByRole("region", { name: "Envíos al Kindle" }));
    expect(panel().getByText("Enviando «b1». Quedan 2 en cola.")).toBeInTheDocument();
    await click("Cancelar pendientes");
    expect(fetchMock).toHaveBeenCalledWith("/api/kindle/deliveries/cancel", expect.objectContaining({ body: "{}" }));

    emitQueue("paused", [delivery("b2", "queued")], "No se pudo conectar.");
    expect(panel().getByText("No se pudo conectar.")).toBeInTheDocument();
    await click("Reanudar");
    expect(fetchMock).toHaveBeenCalledWith("/api/kindle/deliveries/resume", expect.objectContaining({ body: "{}" }));

    emitQueue("idle", [delivery("b2", "sent")]);
    expect(screen.queryByRole("region", { name: "Envíos al Kindle" })).not.toBeInTheDocument();
  });
});
