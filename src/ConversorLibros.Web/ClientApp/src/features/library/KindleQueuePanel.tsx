import { Loader2, PauseCircle } from "lucide-react";
import type { KindleQueueDto } from "../../shared/api/types";
import { Button } from "../../shared/components/Button";

interface KindleQueuePanelProps {
  queue: KindleQueueDto | null;
  busy: boolean;
  onControl: (action: "cancel" | "resume") => void;
}

/** Progress of the Kindle queue. Hidden while there is nothing pending. */
export function KindleQueuePanel({ queue, busy, onControl }: KindleQueuePanelProps) {
  if (!queue || queue.state === "idle") return null;

  const paused = queue.state === "paused";
  const current = queue.deliveries.find((d) => d.status === "sending");
  const queued = queue.deliveries.filter((d) => d.status === "queued").length;
  const progress = [
    current && `Enviando «${current.title}».`,
    queued > 0 && (queued === 1 ? "Queda 1 en cola." : `Quedan ${queued} en cola.`),
  ]
    .filter(Boolean)
    .join(" ");

  return (
    <section
      aria-label="Envíos al Kindle"
      className="rounded-2xl bg-[#131720] border border-[#252C3D] flex flex-wrap items-center gap-3 px-4 py-2.5 text-xs"
    >
      {paused ? (
        <PauseCircle className="w-4 h-4 text-amber-400 shrink-0" />
      ) : (
        <Loader2 className="w-4 h-4 text-[#F59E0B] animate-spin shrink-0" />
      )}
      <div className="flex-1 min-w-0 space-y-0.5">
        {paused && <p className="text-amber-300">{queue.pauseReason ?? "La cola del Kindle está en pausa."}</p>}
        <p className="text-[#93A0B8]">{progress}</p>
      </div>
      {paused && (
        <Button size="sm" disabled={busy} onClick={() => onControl("resume")}>
          Reanudar
        </Button>
      )}
      {queued > 0 && (
        <Button variant="secondary" size="sm" disabled={busy} onClick={() => onControl("cancel")}>
          Cancelar pendientes
        </Button>
      )}
    </section>
  );
}
