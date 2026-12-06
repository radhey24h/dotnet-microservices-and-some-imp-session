// Liveness/readiness probe for Docker and Kubernetes. Deliberately does not call the gateway,
// otherwise a backend outage would restart the UI pods.
export const dynamic = "force-dynamic";

export function GET() {
  return Response.json({ status: "Healthy" });
}
