import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { KindleSettingsResponse } from "../../../shared/api/types";
import { ToastProvider } from "../../../shared/components/Toast";
import { KindleSettingsCard } from "../KindleSettingsCard";

const configured: KindleSettingsResponse = {
  kindleAddress: "lector@kindle.com",
  senderAddress: "yo@example.com",
  smtpHost: "smtp.example.com",
  smtpPort: 587,
  security: "starttls",
  userName: "yo",
  hasPassword: true,
  isConfigured: true,
};

describe("KindleSettingsCard", () => {
  let stored: KindleSettingsResponse;
  let saveError: string | null;
  let fetchMock: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    stored = configured;
    saveError = null;
    fetchMock = vi.fn().mockImplementation((url: string, options?: RequestInit) => {
      if (url === "/api/kindle/test") {
        return Promise.resolve({ ok: true, json: async () => ({ connected: false, message: "Contraseña rechazada." }) });
      }
      if (options?.method === "PUT") {
        if (saveError) return Promise.resolve({ ok: false, status: 400, json: async () => ({ error: saveError }) });
        const { password, ...rest } = JSON.parse(options.body as string);
        stored = { ...rest, hasPassword: stored.hasPassword || password !== "", isConfigured: true };
      }
      return Promise.resolve({ ok: true, json: async () => stored });
    });
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => vi.unstubAllGlobals());

  async function renderCard() {
    render(
      <ToastProvider>
        <KindleSettingsCard />
      </ToastProvider>
    );
    await screen.findByDisplayValue(stored.smtpHost);
  }

  const passwordField = () => screen.getByLabelText<HTMLInputElement>("Contraseña del correo");
  const testButton = () => screen.getByRole("button", { name: "Comprobar correo" });
  const save = () => userEvent.click(screen.getByRole("button", { name: "Guardar Kindle" }));

  it("says that a password is stored without showing it, and explains the Amazon steps", async () => {
    await renderCard();

    expect(passwordField()).toHaveValue("");
    expect(passwordField().placeholder).toMatch(/hay una contraseña guardada/i);
    expect(screen.getByText(/correo electrónico de Enviar a Kindle/i)).toBeInTheDocument();
    expect(screen.getByText(/direcciones autorizadas/i)).toBeInTheDocument();
  });

  it("saves the configuration and clears the typed password", async () => {
    stored = { ...configured, hasPassword: false, isConfigured: false };
    await renderCard();
    expect(screen.getByText("Sin configurar")).toBeInTheDocument();
    expect(testButton()).toBeDisabled();

    await userEvent.type(passwordField(), "secreto");
    await userEvent.selectOptions(screen.getByLabelText("Seguridad"), "ssl");
    await save();

    expect(await screen.findByText("Configurado")).toBeInTheDocument();
    const [, put] = fetchMock.mock.calls.find(([, options]) => options?.method === "PUT")!;
    expect(JSON.parse(put.body)).toEqual({
      kindleAddress: "lector@kindle.com",
      senderAddress: "yo@example.com",
      smtpHost: "smtp.example.com",
      smtpPort: 587,
      security: "ssl",
      userName: "yo",
      password: "secreto",
    });
    expect(passwordField()).toHaveValue("");
  });

  it("shows why the configuration was rejected and keeps what was typed", async () => {
    saveError = "La dirección del Kindle no es válida.";
    await renderCard();

    await userEvent.type(passwordField(), "secreto");
    await save();

    expect(await screen.findByText(saveError)).toBeInTheDocument();
    expect(passwordField()).toHaveValue("secreto");
  });

  it("tests the saved configuration, so not while there are unsaved changes", async () => {
    await renderCard();

    await userEvent.click(testButton());
    expect(await screen.findByText("Contraseña rechazada.")).toBeInTheDocument();
    expect(fetchMock).toHaveBeenCalledWith("/api/kindle/test", { method: "POST" });

    await userEvent.type(screen.getByLabelText("Usuario"), "x");
    expect(testButton()).toBeDisabled();
    expect(screen.queryByText("Contraseña rechazada.")).not.toBeInTheDocument();
  });
});
