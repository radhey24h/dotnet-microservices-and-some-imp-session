import { addTrace } from "./trace-store";
import type {
  BasketCheckout,
  Coupon,
  HealthReport,
  Order,
  Product,
  ShoppingCart,
  ShoppingSummary,
} from "./types";

export const CORRELATION_HEADER = "X-Correlation-ID";
const BASE = "/api/gateway";

/** RFC 7807 problem details as produced by every backend service (plus the correlation id). */
export class ApiError extends Error {
  constructor(
    public readonly status: number,
    public readonly title: string,
    public readonly detail: string | undefined,
    public readonly correlationId: string,
    public readonly errors?: Record<string, string[]>,
  ) {
    super(detail ? `${title}: ${detail}` : title);
    this.name = "ApiError";
  }
}

function newCorrelationId(): string {
  if (typeof crypto !== "undefined" && typeof crypto.randomUUID === "function") {
    return crypto.randomUUID().replaceAll("-", "");
  }
  // crypto.randomUUID needs a secure context; fall back for http://<lan-ip>
  return Array.from({ length: 32 }, () => Math.floor(Math.random() * 16).toString(16)).join("");
}

async function request<T>(
  method: string,
  path: string,
  body?: unknown,
  /** statuses that still carry a meaningful body (e.g. 503 from a health report) */
  allowStatuses: number[] = [],
): Promise<T> {
  const correlationId = newCorrelationId();
  const started = performance.now();
  const trace = (status: number, error?: string) =>
    addTrace({
      id: `${correlationId}-${Math.round(started)}`,
      at: new Date().toISOString(),
      method,
      path,
      status,
      durationMs: Math.round(performance.now() - started),
      correlationId,
      error,
    });

  let response: Response;
  try {
    response = await fetch(`${BASE}/${path}`, {
      method,
      headers: {
        Accept: "application/json",
        [CORRELATION_HEADER]: correlationId,
        ...(body !== undefined ? { "Content-Type": "application/json" } : {}),
      },
      body: body !== undefined ? JSON.stringify(body) : undefined,
      cache: "no-store",
    });
  } catch (e) {
    const message = e instanceof Error ? e.message : "Network error";
    trace(0, message);
    throw new ApiError(0, "Network error", message, correlationId);
  }

  // the server echoes (or replaces) the id - always show the one that was actually logged
  const effectiveId = response.headers.get(CORRELATION_HEADER) ?? correlationId;

  if (!response.ok && !allowStatuses.includes(response.status)) {
    let title = response.statusText || `HTTP ${response.status}`;
    let detail: string | undefined;
    let errors: Record<string, string[]> | undefined;
    try {
      const problem = await response.json();
      title = problem.title ?? title;
      detail = problem.detail;
      errors = problem.errors;
    } catch {
      // Ocelot answers 404/502/503 without a body
    }
    trace(response.status, `${title}${detail ? `: ${detail}` : ""}`);
    throw new ApiError(response.status, title, detail, effectiveId, errors);
  }

  trace(response.status);

  const text = await response.text();
  if (!text) return undefined as T;
  try {
    return JSON.parse(text) as T;
  } catch {
    return text as T;
  }
}

const enc = encodeURIComponent;

export const catalogApi = {
  list: () => request<Product[]>("GET", "Catalog"),
  get: (id: string) => request<Product>("GET", `Catalog/${enc(id)}`),
  byCategory: (category: string) => request<Product[]>("GET", `Catalog/GetProductByCategory/${enc(category)}`),
  byName: (name: string) => request<Product[]>("GET", `Catalog/GetProductByName/${enc(name)}`),
  create: (product: Omit<Product, "id">) => request<Product>("POST", "Catalog", product),
  update: (product: Product) => request<boolean>("PUT", "Catalog", product),
  remove: (id: string) => request<boolean>("DELETE", `Catalog/${enc(id)}`),
};

export const basketApi = {
  get: (userName: string) => request<ShoppingCart>("GET", `Basket/${enc(userName)}`),
  update: (cart: Pick<ShoppingCart, "userName" | "items">) => request<ShoppingCart>("POST", "Basket", cart),
  remove: (userName: string) => request<void>("DELETE", `Basket/${enc(userName)}`),
  checkout: (checkout: BasketCheckout) => request<void>("POST", "Basket/Checkout", checkout),
};

export const discountApi = {
  get: (productName: string) => request<Coupon>("GET", `Discount/${enc(productName)}`),
  create: (coupon: Omit<Coupon, "id">) => request<Coupon>("POST", "Discount", coupon),
  update: (coupon: Coupon) => request<Coupon>("PUT", "Discount", coupon),
  remove: (productName: string) => request<boolean>("DELETE", `Discount/${enc(productName)}`),
};

export const orderApi = {
  list: (userName: string) => request<Order[]>("GET", `Order/${enc(userName)}`),
  create: (order: Omit<Order, "id">) => request<number>("POST", "Order", order),
  update: (order: Order) => request<void>("PUT", "Order", order),
  remove: (id: number) => request<void>("DELETE", `Order/${id}`),
};

export const shoppingApi = {
  get: (userName: string) => request<ShoppingSummary>("GET", `Shopping/${enc(userName)}`),
};

export const healthApi = {
  services: () => request<HealthReport>("GET", "health/services", undefined, [503]),
};
