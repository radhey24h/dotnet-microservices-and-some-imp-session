"use client";

import { useQuery } from "@tanstack/react-query";
import Link from "next/link";
import { catalogApi, healthApi, shoppingApi } from "@/lib/api";
import { useUserName } from "@/lib/user";
import { ErrorBox, PageHeader, Spinner, StatusBadge, money } from "@/components/ui";

const TILES = [
  { href: "/products", title: "Products", text: "Browse, search and manage the catalog (Catalog.API)." },
  { href: "/basket", title: "Basket", text: "Edit the basket and check out (Basket.API, Discount.Grpc)." },
  { href: "/orders", title: "Orders", text: "Order history and administration (Ordering.API)." },
  { href: "/discounts", title: "Discounts", text: "Coupons per product (Discount.API)." },
  { href: "/trace", title: "Trace", text: "Every call with its correlation id, linked to Kibana." },
];

export default function Dashboard() {
  const userName = useUserName();
  const health = useQuery({ queryKey: ["health"], queryFn: healthApi.services, refetchInterval: 15_000 });
  const products = useQuery({ queryKey: ["products"], queryFn: catalogApi.list });
  const summary = useQuery({
    queryKey: ["shopping", userName],
    queryFn: () => shoppingApi.get(userName),
  });

  return (
    <>
      <PageHeader title="Dashboard" subtitle={`Signed in as ${userName}. All data flows through the Ocelot gateway.`} />

      <div className="mb-8 grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
        {TILES.map((t) => (
          <Link key={t.href} href={t.href} className="card transition hover:border-indigo-300 hover:shadow">
            <h2 className="font-semibold">{t.title}</h2>
            <p className="mt-1 text-sm text-slate-500">{t.text}</p>
          </Link>
        ))}
      </div>

      <div className="grid gap-6 lg:grid-cols-2">
        <section className="card">
          <div className="mb-3 flex items-center justify-between">
            <h2 className="font-semibold">Service health</h2>
            {health.data && <StatusBadge status={health.data.status} />}
          </div>
          {health.isPending && <Spinner />}
          {health.error && <ErrorBox error={health.error} />}
          {health.data && (
            <table className="w-full text-sm">
              <tbody>
                {Object.entries(health.data.entries).map(([name, entry]) => (
                  <tr key={name} className="border-t border-slate-100">
                    <td className="py-2 font-medium">{name}</td>
                    <td className="py-2">
                      <StatusBadge status={entry.status} />
                    </td>
                    <td className="py-2 text-right text-slate-500">{Math.round(entry.durationMs)} ms</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </section>

        <section className="card">
          <h2 className="mb-3 font-semibold">Your activity (aggregated)</h2>
          {summary.isPending && <Spinner />}
          {summary.error && <ErrorBox error={summary.error} />}
          {summary.data && (
            <dl className="grid grid-cols-2 gap-4 text-sm">
              <div>
                <dt className="label">Items in basket</dt>
                <dd className="text-2xl font-bold">
                  {summary.data.basketWithProducts.items.reduce((n, i) => n + i.quantity, 0)}
                </dd>
              </div>
              <div>
                <dt className="label">Basket total</dt>
                <dd className="text-2xl font-bold">{money(summary.data.basketWithProducts.totalPrice)}</dd>
              </div>
              <div>
                <dt className="label">Orders</dt>
                <dd className="text-2xl font-bold">{summary.data.orders.length}</dd>
              </div>
              <div>
                <dt className="label">Products in catalog</dt>
                <dd className="text-2xl font-bold">{products.data?.length ?? "–"}</dd>
              </div>
            </dl>
          )}
          <p className="mt-4 text-xs text-slate-400">
            Source: <code>GET /Shopping/{userName}</code> (Shopping.Aggregator: Catalog + Basket + Ordering).
          </p>
        </section>
      </div>
    </>
  );
}
