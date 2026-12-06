"use client";

import { clearTrace, useTrace } from "@/lib/trace-store";
import { CopyText, PageHeader, TraceLink, useAppConfig } from "@/components/ui";

export default function TracePage() {
  const entries = useTrace();
  const { data: config } = useAppConfig();

  return (
    <>
      <PageHeader
        title="Trace"
        subtitle="Every call made by this browser. The correlation id is sent as X-Correlation-ID and stamped on every log line of every service that handled the call."
        actions={
          entries.length > 0 && (
            <button className="btn-secondary" onClick={clearTrace}>
              Clear
            </button>
          )
        }
      />

      {!config?.kibanaUrl && (
        <p className="mb-4 rounded-lg border border-amber-200 bg-amber-50 p-3 text-sm text-amber-800">
          <code>KIBANA_PUBLIC_URL</code> is not set on the UI server, so no Kibana links are shown. Search the logs for{" "}
          <code>CorrelationId : &quot;&lt;id&gt;&quot;</code>.
        </p>
      )}

      {entries.length === 0 ? (
        <p className="py-8 text-center text-slate-500">Nothing yet - use the app and come back.</p>
      ) : (
        <div className="card overflow-x-auto">
          <table className="w-full text-sm">
            <thead>
              <tr className="text-left text-xs uppercase text-slate-500">
                <th className="pb-2">Time</th>
                <th className="pb-2">Call</th>
                <th className="pb-2">Status</th>
                <th className="pb-2 text-right">ms</th>
                <th className="pb-2">Correlation id</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {entries.map((e) => {
                const ok = e.status >= 200 && e.status < 400;
                return (
                  <tr key={e.id} className="border-t border-slate-100 align-top">
                    <td className="whitespace-nowrap py-2 text-slate-500">{new Date(e.at).toLocaleTimeString()}</td>
                    <td className="py-2">
                      <span className="font-mono text-xs font-semibold">{e.method}</span> /{e.path}
                      {e.error && <div className="text-xs text-rose-600">{e.error}</div>}
                    </td>
                    <td className="py-2">
                      <span className={`badge ${ok ? "bg-emerald-100 text-emerald-700" : "bg-rose-100 text-rose-700"}`}>
                        {e.status || "network"}
                      </span>
                    </td>
                    <td className="py-2 text-right">{e.durationMs}</td>
                    <td className="py-2">
                      <CopyText text={e.correlationId} />
                    </td>
                    <td className="py-2 text-right">
                      <TraceLink correlationId={e.correlationId} />
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}
    </>
  );
}
