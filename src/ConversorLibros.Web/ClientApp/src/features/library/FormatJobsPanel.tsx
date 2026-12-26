import { useState } from "react";
import { AlertTriangle, CircleX, Clock, Loader2, X } from "lucide-react";
import type { FormatJobDto } from "../../shared/api/types";
import { isPendingJob } from "./useFormatJobs";

const DISMISSED_KEY = "format-jobs-dismissed";

/** The server keeps finished jobs until it restarts, so dismissals have to survive leaving the page. */
function readDismissed(): string[] {
  try {
    return JSON.parse(sessionStorage.getItem(DISMISSED_KEY) ?? "[]") as string[];
  } catch {
    return [];
  }
}

function JobStatus({ job }: { job: FormatJobDto }) {
  if (job.status === "queued") {
    return (
      <>
        <Clock className="w-4 h-4 text-[#93A0B8] shrink-0" />
        <span className="text-[#93A0B8]">En cola</span>
      </>
    );
  }
  if (job.status === "running") {
    return (
      <>
        <Loader2 className="w-4 h-4 text-[#F59E0B] animate-spin shrink-0" />
        <span className="text-[#93A0B8]">
          {job.kind === "pdf-export" ? "Exportando a PDF…" : "Convirtiendo a EPUB…"}
        </span>
      </>
    );
  }
  return job.error ? (
    <>
      <CircleX className="w-4 h-4 text-rose-400 shrink-0" />
      <span className="text-rose-300">{job.error}</span>
    </>
  ) : (
    <>
      <AlertTriangle className="w-4 h-4 text-amber-400 shrink-0" />
      <span className="text-amber-300">{job.warning}</span>
    </>
  );
}

interface FormatJobsPanelProps {
  jobs: FormatJobDto[];
  onCancel: (job: FormatJobDto) => void;
}

/** Lists pending conversions, plus the finished ones that have something to tell. */
export function FormatJobsPanel({ jobs, onCancel }: FormatJobsPanelProps) {
  const [dismissed, setDismissed] = useState(readDismissed);
  const visible = jobs.filter(
    (job) => isPendingJob(job) || ((job.error || job.warning) && !dismissed.includes(job.id))
  );
  if (visible.length === 0) return null;

  const dismiss = (id: string) => {
    const next = [...dismissed, id];
    setDismissed(next);
    sessionStorage.setItem(DISMISSED_KEY, JSON.stringify(next));
  };

  return (
    <section
      aria-label="Conversiones de formato"
      className="rounded-2xl bg-[#131720] border border-[#252C3D] divide-y divide-[#252C3D]"
    >
      {visible.map((job) => {
        const pending = isPendingJob(job);
        const label = `${pending ? "Cancelar" : "Descartar"} ${job.fileName}`;
        return (
          <div key={job.id} className="flex items-center gap-3 px-4 py-2.5 text-xs">
            <span className="font-medium text-[#EDF0F7] truncate max-w-[40%]" title={job.fileName}>
              {job.fileName}
            </span>
            <div className="flex flex-1 items-center gap-2 min-w-0">
              <JobStatus job={job} />
            </div>
            <button
              type="button"
              aria-label={label}
              title={label}
              onClick={() => (pending ? onCancel(job) : dismiss(job.id))}
              className="p-1 rounded-lg text-[#93A0B8] hover:text-[#EDF0F7] hover:bg-[#1B2130] cursor-pointer"
            >
              <X className="w-4 h-4" />
            </button>
          </div>
        );
      })}
    </section>
  );
}
