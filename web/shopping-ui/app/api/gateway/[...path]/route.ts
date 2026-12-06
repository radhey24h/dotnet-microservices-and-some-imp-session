import { randomUUID } from "node:crypto";
import type { NextRequest } from "next/server";

// BFF proxy: the browser only talks to this origin, the gateway URL stays a server-side setting
// (GATEWAY_URL), so the same image works in docker-compose and in Kubernetes without CORS.

const GATEWAY_URL = (process.env.GATEWAY_URL ?? "http://localhost:5010").replace(/\/$/, "");
const HEADER = "x-correlation-id";
const HOP_BY_HOP = new Set(["connection", "keep-alive", "transfer-encoding", "content-encoding", "content-length"]);

async function proxy(request: NextRequest, ctx: RouteContext<"/api/gateway/[...path]">) {
  const { path } = await ctx.params;
  const correlationId = request.headers.get(HEADER) ?? randomUUID().replaceAll("-", "");
  const target = `${GATEWAY_URL}/${path.map(encodeURIComponent).join("/")}${request.nextUrl.search}`;

  const headers = new Headers({ Accept: request.headers.get("accept") ?? "application/json", [HEADER]: correlationId });
  // The gateway rate-limits per client id (Basket/Checkout). Without this every visitor would share the
  // address of this server and hit the same limit; behind the ALB the browser address is in X-Forwarded-For.
  headers.set("Oc-Client", request.headers.get("x-forwarded-for")?.split(",")[0].trim() || "web-ui");
  const contentType = request.headers.get("content-type");
  if (contentType) headers.set("content-type", contentType);

  const hasBody = !["GET", "HEAD"].includes(request.method);
  const started = Date.now();

  try {
    const upstream = await fetch(target, {
      method: request.method,
      headers,
      body: hasBody ? await request.text() : undefined,
      cache: "no-store",
      redirect: "manual",
      signal: AbortSignal.timeout(30_000),
    });

    const responseHeaders = new Headers();
    upstream.headers.forEach((value, key) => {
      if (!HOP_BY_HOP.has(key.toLowerCase())) responseHeaders.set(key, value);
    });
    responseHeaders.set(HEADER, upstream.headers.get(HEADER) ?? correlationId);

    log("info", request.method, target, upstream.status, started, correlationId);
    return new Response(upstream.status === 204 ? null : await upstream.arrayBuffer(), {
      status: upstream.status,
      headers: responseHeaders,
    });
  } catch (error) {
    const message = error instanceof Error ? error.message : String(error);
    log("error", request.method, target, 502, started, correlationId, message);
    return Response.json(
      {
        type: "https://tools.ietf.org/html/rfc9110#section-15.6.3",
        title: "Gateway unreachable",
        status: 502,
        detail: `The UI server could not reach the API gateway (${GATEWAY_URL}): ${message}`,
        correlationId,
      },
      { status: 502, headers: { [HEADER]: correlationId } },
    );
  }
}

// One JSON line per call so that container logs of the UI can be searched for the same correlation id.
function log(
  level: "info" | "error",
  method: string,
  target: string,
  status: number,
  started: number,
  correlationId: string,
  error?: string,
) {
  const line = JSON.stringify({
    "@t": new Date().toISOString(),
    level,
    app: "shopping-ui",
    message: `${method} ${target} -> ${status}`,
    durationMs: Date.now() - started,
    CorrelationId: correlationId,
    ...(error ? { error } : {}),
  });
  (level === "error" ? console.error : console.log)(line);
}

export {
  proxy as GET,
  proxy as POST,
  proxy as PUT,
  proxy as DELETE,
  proxy as PATCH,
};
