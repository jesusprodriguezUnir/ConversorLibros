import { useEffect, useRef, useState } from "react";
import { Plug, Save, Send } from "lucide-react";
import { api } from "../../shared/api/client";
import type { KindleSettingsRequest, KindleSettingsResponse, KindleTestResponse } from "../../shared/api/types";
import { Button } from "../../shared/components/Button";
import { Card } from "../../shared/components/Card";
import { useToast } from "../../shared/components/Toast";
import { HealthBadge } from "./HealthBadge";

const FIELD_CLASS =
  "w-full px-3.5 py-2 rounded-xl bg-[#0B0D12] border border-[#252C3D] focus:border-[#F59E0B] focus:outline-none font-mono text-xs text-[#EDF0F7]";

const TEXT_FIELDS = [
  { field: "kindleAddress", label: "Dirección del Kindle", placeholder: "nombre@kindle.com" },
  { field: "senderAddress", label: "Dirección del remitente", placeholder: "Tu correo autorizado en Amazon" },
  { field: "smtpHost", label: "Servidor SMTP", placeholder: "smtp.gmail.com" },
  { field: "userName", label: "Usuario", placeholder: "Normalmente, tu dirección de correo" },
] as const;

const EMPTY: KindleSettingsRequest = {
  kindleAddress: "",
  senderAddress: "",
  smtpHost: "",
  smtpPort: 587,
  security: "starttls",
  userName: "",
  password: "",
};

function toForm({ hasPassword: _, isConfigured: __, ...settings }: KindleSettingsResponse): KindleSettingsRequest {
  return { ...settings, password: "" };
}

/** Saved apart from the rest of the settings, because the server keeps the password in its own store. */
export function KindleSettingsCard() {
  const { showToast } = useToast();
  const sectionRef = useRef<HTMLElement>(null);
  const [form, setForm] = useState<KindleSettingsRequest>(EMPTY);
  const [stored, setStored] = useState<KindleSettingsResponse | null>(null);
  const [dirty, setDirty] = useState(false);
  const [saving, setSaving] = useState(false);
  const [testing, setTesting] = useState(false);
  const [testResult, setTestResult] = useState<KindleTestResponse | null>(null);

  useEffect(() => {
    api
      .getKindleSettings()
      .then((res) => {
        setStored(res);
        setForm(toForm(res));
        // The library links here when the Kindle is not configured.
        if (window.location.hash === "#kindle") sectionRef.current?.scrollIntoView?.();
      })
      .catch((err) => {
        showToast(err instanceof Error ? err.message : "No se pudo cargar la configuración del Kindle.", "error");
      });
  }, [showToast]);

  const change = (patch: Partial<KindleSettingsRequest>) => {
    setForm((f) => ({ ...f, ...patch }));
    setDirty(true);
    setTestResult(null);
  };

  const handleSave = async () => {
    setSaving(true);
    try {
      const res = await api.saveKindleSettings(form);
      setStored(res);
      setForm(toForm(res));
      setDirty(false);
      showToast("Configuración del Kindle guardada.", "success");
    } catch (err) {
      showToast(err instanceof Error ? err.message : "No se pudo guardar la configuración del Kindle.", "error");
    } finally {
      setSaving(false);
    }
  };

  const handleTest = async () => {
    setTesting(true);
    try {
      setTestResult(await api.testKindle());
    } catch (err) {
      setTestResult({ connected: false, message: err instanceof Error ? err.message : "Error al probar la conexión." });
    } finally {
      setTesting(false);
    }
  };

  return (
    <section ref={sectionRef} id="kindle" aria-label="Envío al Kindle">
      <Card className="space-y-4">
        <div className="flex items-center justify-between gap-3">
          <div className="flex items-center gap-2.5">
            <div className="w-8 h-8 rounded-lg bg-[#1B2130] border border-[#2A3347] flex items-center justify-center">
              <Send className="w-4 h-4 text-[#F59E0B]" />
            </div>
            <div>
              <h2 className="text-sm font-semibold text-[#EDF0F7]">Envío al Kindle</h2>
              <p className="text-xs text-[#93A0B8]">Opcional para enviar tus libros por correo a tu Kindle</p>
            </div>
          </div>
          {stored && (
            <HealthBadge
              status={stored.isConfigured ? "ready" : "warning"}
              label={stored.isConfigured ? "Configurado" : "Sin configurar"}
            />
          )}
        </div>

        <ol className="list-decimal pl-4 space-y-1 text-xs text-[#93A0B8]">
          <li>
            En Amazon, abre{" "}
            <a
              href="https://www.amazon.es/hz/mycd/myx"
              target="_blank"
              rel="noreferrer"
              className="text-[#F59E0B] hover:underline"
            >
              Gestionar contenido y dispositivos
            </a>{" "}
            y entra en Preferencias, Configuración de documentos personales.
          </li>
          <li>Copia el correo electrónico de Enviar a Kindle de tu dispositivo: termina en @kindle.com.</li>
          <li>Añade la dirección del remitente a la lista de direcciones autorizadas; si no, Amazon rechaza los libros.</li>
        </ol>

        <div className="grid grid-cols-1 sm:grid-cols-2 gap-3 text-xs text-[#93A0B8]">
          {TEXT_FIELDS.map(({ field, label, placeholder }) => (
            <label key={field} className="space-y-1.5">
              <span className="block">{label}</span>
              <input
                type="text"
                value={form[field]}
                onChange={(e) => change({ [field]: e.target.value })}
                placeholder={placeholder}
                className={FIELD_CLASS}
              />
            </label>
          ))}
          <label className="space-y-1.5">
            <span className="block">Puerto</span>
            <input
              type="number"
              min={1}
              max={65535}
              value={form.smtpPort}
              onChange={(e) => change({ smtpPort: Number(e.target.value) })}
              className={FIELD_CLASS}
            />
          </label>
          <label className="space-y-1.5">
            <span className="block">Seguridad</span>
            <select
              value={form.security}
              onChange={(e) => change({ security: e.target.value as KindleSettingsRequest["security"] })}
              className={FIELD_CLASS}
            >
              <option value="starttls">STARTTLS (normalmente, puerto 587)</option>
              <option value="ssl">SSL/TLS (normalmente, puerto 465)</option>
            </select>
          </label>
        </div>

        <div className="space-y-1.5 text-xs text-[#93A0B8]">
          <label className="block space-y-1.5">
            <span className="block">Contraseña del correo</span>
            <input
              type="password"
              autoComplete="new-password"
              value={form.password}
              onChange={(e) => change({ password: e.target.value })}
              placeholder={stored?.hasPassword ? "Hay una contraseña guardada; escribe para cambiarla" : "Sin contraseña guardada"}
              className={FIELD_CLASS}
            />
          </label>
          <p>Se guarda cifrada en este equipo. Algunos proveedores, como Gmail, exigen una contraseña de aplicación.</p>
        </div>

        <div className="flex flex-wrap items-center gap-3">
          <Button
            size="sm"
            loading={saving}
            disabled={!stored}
            icon={<Save className="w-3.5 h-3.5" />}
            onClick={() => void handleSave()}
          >
            Guardar Kindle
          </Button>
          <Button
            variant="secondary"
            size="sm"
            loading={testing}
            disabled={dirty || !stored?.isConfigured}
            title="Prueba la configuración guardada, sin enviar ningún mensaje"
            icon={<Plug className="w-3.5 h-3.5" />}
            onClick={() => void handleTest()}
          >
            Comprobar correo
          </Button>
          {testResult && (
            <span className={`text-xs ${testResult.connected ? "text-emerald-300" : "text-rose-300"}`}>
              {testResult.message}
            </span>
          )}
        </div>
      </Card>
    </section>
  );
}
