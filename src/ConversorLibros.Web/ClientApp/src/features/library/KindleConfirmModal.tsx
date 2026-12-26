import type { KindleEnqueueResponse } from "../../shared/api/types";
import { Button } from "../../shared/components/Button";
import { Modal } from "../../shared/components/Modal";

interface KindleConfirmModalProps {
  /** Result of the dry run, or null while there is nothing to confirm. */
  counts: KindleEnqueueResponse | null;
  busy: boolean;
  onConfirm: () => void;
  onClose: () => void;
}

export function KindleConfirmModal({ counts, busy, onConfirm, onClose }: KindleConfirmModalProps) {
  if (!counts) return null;

  const { queued, alreadySent, alreadyQueued, noEpub } = counts;
  const skipped = alreadySent + alreadyQueued + noEpub;
  const reasons = [
    alreadySent > 0 && `${alreadySent} ya ${alreadySent === 1 ? "enviado" : "enviados"}`,
    alreadyQueued > 0 && `${alreadyQueued} en la cola`,
    noEpub > 0 && `${noEpub} sin EPUB`,
  ].filter(Boolean);

  return (
    <Modal
      open
      title="Enviar al Kindle"
      onClose={onClose}
      footer={
        <>
          <Button variant="ghost" size="sm" onClick={onClose}>
            Cancelar
          </Button>
          <Button size="sm" loading={busy} disabled={queued === 0} onClick={onConfirm}>
            Enviar
          </Button>
        </>
      }
    >
      <div className="space-y-2 text-sm text-[#CBD5E1]">
        <p>
          {queued === 0
            ? "No hay libros nuevos que enviar."
            : queued === 1
              ? "Se enviará 1 libro."
              : `Se enviarán ${queued} libros.`}
        </p>
        {skipped > 0 && (
          <p className="text-[#93A0B8]">
            {skipped === 1 ? "Se omitirá" : "Se omitirán"} {skipped}: {reasons.join(", ")}.
          </p>
        )}
        {queued > 0 && <p className="text-xs text-[#93A0B8]">Cada libro sale en un correo distinto, uno detrás de otro.</p>}
      </div>
    </Modal>
  );
}
