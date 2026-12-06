"use client";

import { useQuery } from "@tanstack/react-query";
import { useEffect, useState, type ReactNode } from "react";
import { ApiError } from "@/lib/api";
import { kibanaTraceUrl } from "@/lib/kibana";

export function useAppConfig() {
  return useQuery({
    queryKey: ["app-config"],
    queryFn: async () => (await fetch("/api/config")).json() as Promise<{ kibanaUrl: string }>,
    staleTime: Infinity,
  });
}

export function TraceLink({ correlationId }: { correlationId: string }) {
  const { data } = useAppConfig();
  if (!data?.kibanaUrl) return null;
  return (
    <a
      href={kibanaTraceUrl(data.kibanaUrl, correlationId)}
      target="_blank"
      rel="noreferrer"
      className="font-medium text-indigo-600 underline underline-offset-2"
    >
      Trace in Kibana
    </a>
  );
}

export function CopyText({ text }: { text: string }) {
  const [copied, setCopied] = useState(false);
  return (
    <button
      type="button"
      className="rounded bg-slate-100 px-1.5 py-0.5 font-mono text-xs text-slate-700 hover:bg-slate-200"
      title="Copy"
      onClick={async () => {
        await navigator.clipboard?.writeText(text);
        setCopied(true);
        setTimeout(() => setCopied(false), 1200);
      }}
    >
      {copied ? "copied" : text}
    </button>
  );
}

/** Shows a failed API call together with the correlation id needed to find every log line of that call. */
export function ErrorBox({ error }: { error: unknown }) {
  if (!error) return null;
  const api = error instanceof ApiError ? error : null;

  return (
    <div role="alert" className="rounded-lg border border-rose-200 bg-rose-50 p-4 text-sm text-rose-800">
      <p className="font-semibold">
        {api ? `${api.title}${api.status ? ` (HTTP ${api.status})` : ""}` : "Something went wrong"}
      </p>
      {(api?.detail || (!api && error instanceof Error)) && (
        <p className="mt-1">{api?.detail ?? (error as Error).message}</p>
      )}
      {api?.errors && (
        <ul className="mt-2 list-disc pl-5">
          {Object.entries(api.errors).flatMap(([field, messages]) =>
            messages.map((m) => (
              <li key={`${field}-${m}`}>
                <b>{field}</b>: {m}
              </li>
            )),
          )}
        </ul>
      )}
      {api && (
        <p className="mt-3 flex flex-wrap items-center gap-2 text-xs text-rose-700">
          Correlation id <CopyText text={api.correlationId} />
          <TraceLink correlationId={api.correlationId} />
        </p>
      )}
    </div>
  );
}

export function Spinner({ label = "Loading..." }: { label?: string }) {
  return <p className="py-8 text-center text-sm text-slate-500">{label}</p>;
}

export function PageHeader({ title, subtitle, actions }: { title: string; subtitle?: string; actions?: ReactNode }) {
  return (
    <div className="mb-6 flex flex-wrap items-end justify-between gap-3">
      <div>
        <h1 className="text-2xl font-bold tracking-tight">{title}</h1>
        {subtitle && <p className="mt-1 text-sm text-slate-500">{subtitle}</p>}
      </div>
      {actions && <div className="flex items-center gap-2">{actions}</div>}
    </div>
  );
}

export function Modal({ title, onClose, children }: { title: string; onClose: () => void; children: ReactNode }) {
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => e.key === "Escape" && onClose();
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [onClose]);

  return (
    <div className="fixed inset-0 z-50 flex items-start justify-center overflow-y-auto bg-slate-900/50 p-4 pt-16" onMouseDown={onClose}>
      <div
        role="dialog"
        aria-modal="true"
        aria-label={title}
        className="w-full max-w-2xl rounded-xl bg-white p-6 shadow-xl"
        onMouseDown={(e) => e.stopPropagation()}
      >
        <div className="mb-4 flex items-center justify-between">
          <h2 className="text-lg font-semibold">{title}</h2>
          <button type="button" className="text-slate-400 hover:text-slate-700" onClick={onClose} aria-label="Close">
            ✕
          </button>
        </div>
        {children}
      </div>
    </div>
  );
}

export function Field({ label, children }: { label: string; children: ReactNode }) {
  return (
    <label className="block">
      <span className="label">{label}</span>
      {children}
    </label>
  );
}

export const money = (value: number) =>
  new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" }).format(value);

export function StatusBadge({ status }: { status: string }) {
  const tone =
    status === "Healthy"
      ? "bg-emerald-100 text-emerald-700"
      : status === "Degraded"
        ? "bg-amber-100 text-amber-700"
        : "bg-rose-100 text-rose-700";
  return <span className={`badge ${tone}`}>{status}</span>;
}
