import { useEffect, useRef, useState } from "react";
import type { FormatJobDto } from "../../shared/api/types";
import { useToast } from "../../shared/components/Toast";

export function isPendingJob(job: FormatJobDto): boolean {
  return job.status === "queued" || job.status === "running";
}

/**
 * Follows the format job queue. `onCompleted` receives the jobs completed since the previous event, including
 * those that were queued and finished in between, but not the ones that were already complete on the first event.
 */
export function useFormatJobs(onCompleted: (jobs: FormatJobDto[]) => void): FormatJobDto[] {
  const { showToast } = useToast();
  const [jobs, setJobs] = useState<FormatJobDto[]>([]);
  const onCompletedRef = useRef(onCompleted);

  useEffect(() => {
    onCompletedRef.current = onCompleted;
  }, [onCompleted]);

  useEffect(() => {
    let completedIds: Set<string> | null = null;

    // EventSource reconnects on its own, so transport errors stay quiet.
    const source = new EventSource("/api/formats/events");
    source.addEventListener("jobs", (event: MessageEvent) => {
      let next: FormatJobDto[];
      try {
        next = JSON.parse(event.data) as FormatJobDto[];
      } catch {
        showToast("Se recibió un evento de formatos no válido.", "error");
        return;
      }

      const known = completedIds;
      const completed = next.filter((job) => job.status === "completed");
      completedIds = new Set(completed.map((job) => job.id));
      setJobs(next);

      const fresh = known ? completed.filter((job) => !known.has(job.id)) : [];
      if (fresh.length > 0) onCompletedRef.current(fresh);
    });

    return () => source.close();
  }, [showToast]);

  return jobs;
}
