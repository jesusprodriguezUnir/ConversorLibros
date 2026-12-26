import type { ComponentProps } from "react";
import type { KindleDeliveryDto } from "../../shared/api/types";
import { Badge } from "../../shared/components/Badge";

// The mail server accepting a message does not prove that it reached the Kindle, hence "Enviado a Amazon".
const STATUS: Record<KindleDeliveryDto["status"], { label: string; tone: ComponentProps<typeof Badge>["tone"] }> = {
  queued: { label: "En cola", tone: "neutral" },
  sending: { label: "Enviando", tone: "warning" },
  sent: { label: "Enviado a Amazon", tone: "success" },
  failed: { label: "Fallido", tone: "error" },
  too_large: { label: "Demasiado grande", tone: "error" },
  cancelled: { label: "Cancelado", tone: "neutral" },
};

export function KindleStatusBadge({ status }: { status: KindleDeliveryDto["status"] }) {
  const { label, tone } = STATUS[status];
  return <Badge tone={tone}>{label}</Badge>;
}
