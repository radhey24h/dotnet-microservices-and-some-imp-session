// Runtime (not build-time) settings for the browser. Read per request so one image serves every environment.
export const dynamic = "force-dynamic";

export function GET() {
  return Response.json({ kibanaUrl: process.env.KIBANA_PUBLIC_URL ?? "" });
}
