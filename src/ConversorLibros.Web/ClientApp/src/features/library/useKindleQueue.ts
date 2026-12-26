import { useEffect, useState } from "react";
import type { KindleQueueDto } from "../../shared/api/types";
import { useToast } from "../../shared/components/Toast";

/** Follows the Kindle delivery queue. Null until the server sends it for the first time. */
export function useKindleQueue(): KindleQueueDto | null {
  const { showToast } = useToast();
  const [queue, setQueue] = useState<KindleQueueDto | null>(null);

  useEffect(() => {
    // EventSource reconnects on its own, so transport errors stay quiet.
    const source = new EventSource("/api/kindle/deliveries/events");
    source.addEventListener("deliveries", (event: MessageEvent) => {
      try {
        setQueue(JSON.parse(event.data) as KindleQueueDto);
      } catch {
        showToast("Se recibió un evento del Kindle no válido.", "error");
      }
    });

    return () => source.close();
  }, [showToast]);

  return queue;
}
