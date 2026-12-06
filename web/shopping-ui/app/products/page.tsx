"use client";

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import Link from "next/link";
import { useState, type FormEvent } from "react";
import { catalogApi } from "@/lib/api";
import { addProductToBasket } from "@/lib/basket-actions";
import { useUserName } from "@/lib/user";
import type { Product } from "@/lib/types";
import { ErrorBox, Field, Modal, PageHeader, Spinner, money } from "@/components/ui";

const EMPTY: Omit<Product, "id"> = { name: "", category: "", summary: "", description: "", imageFile: "", price: 0 };

export default function ProductsPage() {
  const qc = useQueryClient();
  const userName = useUserName();
  const [search, setSearch] = useState("");
  const [query, setQuery] = useState("");
  const [category, setCategory] = useState("");
  const [editing, setEditing] = useState<Product | "new" | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const all = useQuery({ queryKey: ["products"], queryFn: catalogApi.list });
  const categories = [...new Set((all.data ?? []).map((p) => p.category))].sort();

  // search -> GET /Catalog/GetProductByName/{name}, category -> GET /Catalog/GetProductByCategory/{category}
  const products = useQuery({
    queryKey: ["products", "filtered", query, category],
    queryFn: async () => {
      if (query) {
        const byName = await catalogApi.byName(query);
        return category ? byName.filter((p) => p.category === category) : byName;
      }
      return category ? catalogApi.byCategory(category) : catalogApi.list();
    },
  });

  const addToBasket = useMutation({
    mutationFn: (product: Product) => addProductToBasket(userName, product),
    onSuccess: (_, product) => {
      setNotice(`${product.name} added to the basket of ${userName}.`);
      qc.invalidateQueries({ queryKey: ["basket"] });
    },
  });

  const remove = useMutation({
    mutationFn: (id: string) => catalogApi.remove(id),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["products"] }),
  });

  return (
    <>
      <PageHeader
        title="Products"
        subtitle="Catalog.API - list, search, filter, create, update and delete."
        actions={
          <button className="btn-primary" onClick={() => setEditing("new")}>
            New product
          </button>
        }
      />

      <form
        className="mb-6 flex flex-wrap items-end gap-3"
        onSubmit={(e: FormEvent) => {
          e.preventDefault();
          setQuery(search.trim());
        }}
      >
        <div className="min-w-56 flex-1">
          <Field label="Search by name">
            <input className="input" value={search} onChange={(e) => setSearch(e.target.value)} placeholder="e.g. iPhone" />
          </Field>
        </div>
        <div className="w-56">
          <Field label="Category">
            <select className="input" value={category} onChange={(e) => setCategory(e.target.value)}>
              <option value="">All</option>
              {categories.map((c) => (
                <option key={c}>{c}</option>
              ))}
            </select>
          </Field>
        </div>
        <button className="btn-secondary">Search</button>
        {(query || category) && (
          <button
            type="button"
            className="btn-secondary"
            onClick={() => {
              setSearch("");
              setQuery("");
              setCategory("");
            }}
          >
            Reset
          </button>
        )}
      </form>

      {notice && (
        <p className="mb-4 rounded-lg border border-emerald-200 bg-emerald-50 p-3 text-sm text-emerald-800">
          {notice} <Link href="/basket" className="font-medium underline">Go to basket</Link>
        </p>
      )}
      <div className="mb-4 space-y-3">
        <ErrorBox error={products.error ?? addToBasket.error ?? remove.error} />
      </div>

      {products.isPending && <Spinner />}
      {products.data?.length === 0 && <p className="py-8 text-center text-slate-500">No products found.</p>}

      <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
        {products.data?.map((p) => (
          <article key={p.id} className="card flex flex-col">
            <div className="flex items-start justify-between gap-2">
              <Link href={`/products/${p.id}`} className="font-semibold hover:text-indigo-600">
                {p.name}
              </Link>
              <span className="badge bg-slate-100 text-slate-600">{p.category}</span>
            </div>
            <p className="mt-2 line-clamp-3 flex-1 text-sm text-slate-500">{p.summary}</p>
            <p className="mt-3 text-lg font-bold">{money(p.price)}</p>
            <div className="mt-3 flex gap-2">
              <button className="btn-primary flex-1" disabled={addToBasket.isPending} onClick={() => addToBasket.mutate(p)}>
                Add to basket
              </button>
              <button className="btn-secondary" onClick={() => setEditing(p)}>
                Edit
              </button>
              <button
                className="btn-danger"
                disabled={remove.isPending}
                onClick={() => confirm(`Delete "${p.name}"?`) && remove.mutate(p.id)}
              >
                Delete
              </button>
            </div>
          </article>
        ))}
      </div>

      {editing && <ProductForm product={editing === "new" ? null : editing} onClose={() => setEditing(null)} />}
    </>
  );
}

function ProductForm({ product, onClose }: { product: Product | null; onClose: () => void }) {
  const qc = useQueryClient();
  const [form, setForm] = useState<Omit<Product, "id">>(product ? { ...product } : EMPTY);
  const set = <K extends keyof typeof form>(key: K, value: (typeof form)[K]) => setForm((f) => ({ ...f, [key]: value }));

  const save = useMutation({
    mutationFn: (): Promise<unknown> => (product ? catalogApi.update({ ...form, id: product.id }) : catalogApi.create(form)),
    onSuccess: async () => {
      await qc.invalidateQueries({ queryKey: ["products"] });
      onClose();
    },
  });

  return (
    <Modal title={product ? `Edit ${product.name}` : "New product"} onClose={onClose}>
      <form
        className="grid gap-4 sm:grid-cols-2"
        onSubmit={(e) => {
          e.preventDefault();
          save.mutate();
        }}
      >
        <Field label="Name">
          <input className="input" required value={form.name} onChange={(e) => set("name", e.target.value)} />
        </Field>
        <Field label="Category">
          <input className="input" required value={form.category} onChange={(e) => set("category", e.target.value)} />
        </Field>
        <div className="sm:col-span-2">
          <Field label="Summary">
            <input className="input" value={form.summary} onChange={(e) => set("summary", e.target.value)} />
          </Field>
        </div>
        <div className="sm:col-span-2">
          <Field label="Description">
            <textarea className="input" rows={3} value={form.description} onChange={(e) => set("description", e.target.value)} />
          </Field>
        </div>
        <Field label="Image file">
          <input className="input" value={form.imageFile} onChange={(e) => set("imageFile", e.target.value)} />
        </Field>
        <Field label="Price">
          <input
            className="input"
            type="number"
            min={0}
            step="0.01"
            required
            value={form.price}
            onChange={(e) => set("price", Number(e.target.value))}
          />
        </Field>
        <div className="sm:col-span-2">
          <ErrorBox error={save.error} />
        </div>
        <div className="flex justify-end gap-2 sm:col-span-2">
          <button type="button" className="btn-secondary" onClick={onClose}>
            Cancel
          </button>
          <button className="btn-primary" disabled={save.isPending}>
            {save.isPending ? "Saving..." : "Save"}
          </button>
        </div>
      </form>
    </Modal>
  );
}
