"use client";

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { catalogApi, discountApi } from "@/lib/api";
import type { Coupon } from "@/lib/types";
import { ErrorBox, Field, PageHeader, Spinner, money } from "@/components/ui";

export default function DiscountsPage() {
  const qc = useQueryClient();
  const [input, setInput] = useState("");
  const [productName, setProductName] = useState("");
  const [draft, setDraft] = useState<{ forName: string; value: Omit<Coupon, "id"> } | null>(null);

  const products = useQuery({ queryKey: ["products"], queryFn: catalogApi.list });
  // Discount.API has no "list" endpoint: a coupon is looked up by product name (404 means there is none).
  const coupon = useQuery({
    queryKey: ["discount", productName],
    queryFn: () => discountApi.get(productName),
    enabled: !!productName,
    retry: false,
  });

  const existing = coupon.data && coupon.data.id > 0 ? coupon.data : null;
  const form =
    draft?.forName === productName
      ? draft.value
      : { productName, description: existing?.description ?? "", amount: existing?.amount ?? 0 };
  const setForm = (value: Omit<Coupon, "id">) => setDraft({ forName: productName, value });

  const done = () => {
    setDraft(null);
    return qc.invalidateQueries({ queryKey: ["discount"] });
  };
  const create = useMutation({ mutationFn: () => discountApi.create(form), onSuccess: done });
  const update = useMutation({ mutationFn: () => discountApi.update({ ...form, id: existing!.id }), onSuccess: done });
  const remove = useMutation({ mutationFn: () => discountApi.remove(productName), onSuccess: done });
  const busy = create.isPending || update.isPending || remove.isPending;

  return (
    <>
      <PageHeader title="Discounts" subtitle="Discount.API - one coupon per product; Basket.API applies it through Discount.Grpc." />

      <form
        className="mb-6 flex flex-wrap items-end gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          setProductName(input.trim());
        }}
      >
        <div className="min-w-64 flex-1">
          <Field label="Product name">
            <input
              className="input"
              list="product-names"
              value={input}
              onChange={(e) => setInput(e.target.value)}
              placeholder="e.g. IPhone X"
            />
          </Field>
          <datalist id="product-names">
            {products.data?.map((p) => <option key={p.id} value={p.name} />)}
          </datalist>
        </div>
        <button className="btn-primary" disabled={!input.trim()}>
          Look up
        </button>
      </form>

      {coupon.isFetching && <Spinner />}
      <div className="mb-4">
        <ErrorBox error={coupon.error ?? create.error ?? update.error ?? remove.error} />
      </div>

      {productName && coupon.data && !coupon.isFetching && (
        <section className="card max-w-xl">
          <h2 className="mb-1 font-semibold">{productName}</h2>
          <p className="mb-4 text-sm text-slate-500">
            {existing ? `Coupon #${existing.id} - currently ${money(existing.amount)} off.` : "No coupon yet - create one below."}
          </p>
          <form
            className="grid gap-4"
            onSubmit={(e) => {
              e.preventDefault();
              (existing ? update : create).mutate();
            }}
          >
            <Field label="Description">
              <input
                className="input"
                value={form.description}
                onChange={(e) => setForm({ ...form, description: e.target.value })}
              />
            </Field>
            <Field label="Amount (off the unit price)">
              <input
                className="input"
                type="number"
                min={0}
                step="0.01"
                value={form.amount}
                onChange={(e) => setForm({ ...form, amount: Number(e.target.value) })}
              />
            </Field>
            <div className="flex justify-end gap-2">
              {existing && (
                <button
                  type="button"
                  className="btn-danger"
                  disabled={busy}
                  onClick={() => confirm(`Delete the coupon of "${productName}"?`) && remove.mutate()}
                >
                  Delete
                </button>
              )}
              <button className="btn-primary" disabled={busy}>
                {existing ? "Update coupon" : "Create coupon"}
              </button>
            </div>
          </form>
        </section>
      )}
    </>
  );
}
