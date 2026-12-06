"use client";

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { use, useState } from "react";
import { orderApi } from "@/lib/api";
import { useUserName } from "@/lib/user";
import { PAYMENT_METHODS, type Order } from "@/lib/types";
import { ErrorBox, Field, Modal, PageHeader, Spinner, money } from "@/components/ui";

const maskCard = (n: string) => (n.length > 4 ? `•••• ${n.slice(-4)}` : n);

const blank = (userName: string): Omit<Order, "id"> => ({
  userName,
  totalPrice: 0,
  firstName: "",
  lastName: "",
  emailAddress: "",
  addressLine: "",
  country: "",
  state: "",
  zipCode: "",
  cardName: "",
  cardNumber: "",
  expiration: "",
  cvv: "",
  paymentMethod: 1,
});

export default function OrdersPage({ searchParams }: PageProps<"/orders">) {
  const placed = !!use(searchParams).placed;
  const qc = useQueryClient();
  const userName = useUserName();
  const [editing, setEditing] = useState<Order | "new" | null>(null);

  // After a checkout the order is created asynchronously (RabbitMQ -> Ordering.API), so poll for a short while.
  const orders = useQuery({
    queryKey: ["orders", userName],
    queryFn: () => orderApi.list(userName),
    refetchInterval: (query) => (placed && (query.state.dataUpdateCount ?? 0) < 8 ? 2_000 : false),
  });

  const remove = useMutation({
    mutationFn: (id: number) => orderApi.remove(id),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["orders"] }),
  });

  return (
    <>
      <PageHeader
        title="Orders"
        subtitle={`Ordering.API for "${userName}".`}
        actions={
          <button className="btn-primary" onClick={() => setEditing("new")}>
            New order
          </button>
        }
      />

      {placed && (
        <p className="mb-4 rounded-lg border border-emerald-200 bg-emerald-50 p-3 text-sm text-emerald-800">
          Checkout accepted. The order is created asynchronously - this list refreshes automatically.
        </p>
      )}
      <div className="mb-4">
        <ErrorBox error={orders.error ?? remove.error} />
      </div>
      {orders.isPending && <Spinner />}
      {orders.data?.length === 0 && <p className="py-8 text-center text-slate-500">No orders yet.</p>}

      {orders.data && orders.data.length > 0 && (
        <div className="card overflow-x-auto">
          <table className="w-full text-sm">
            <thead>
              <tr className="text-left text-xs uppercase text-slate-500">
                <th className="pb-2">#</th>
                <th className="pb-2">Customer</th>
                <th className="pb-2">Ship to</th>
                <th className="pb-2">Payment</th>
                <th className="pb-2 text-right">Total</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {orders.data.map((o) => (
                <tr key={o.id} className="border-t border-slate-100">
                  <td className="py-3 font-mono">{o.id}</td>
                  <td className="py-3">
                    {o.firstName} {o.lastName}
                    <div className="text-xs text-slate-500">{o.emailAddress}</div>
                  </td>
                  <td className="py-3">
                    {o.addressLine}
                    <div className="text-xs text-slate-500">
                      {[o.state, o.zipCode, o.country].filter(Boolean).join(", ")}
                    </div>
                  </td>
                  <td className="py-3">
                    {PAYMENT_METHODS[o.paymentMethod] ?? o.paymentMethod}
                    <div className="font-mono text-xs text-slate-500">{maskCard(o.cardNumber)}</div>
                  </td>
                  <td className="py-3 text-right font-semibold">{money(o.totalPrice)}</td>
                  <td className="py-3 text-right whitespace-nowrap">
                    <button className="btn-secondary mr-2 px-2.5 py-1" onClick={() => setEditing(o)}>
                      Edit
                    </button>
                    <button
                      className="btn-danger px-2.5 py-1"
                      disabled={remove.isPending}
                      onClick={() => confirm(`Delete order ${o.id}?`) && remove.mutate(o.id)}
                    >
                      Delete
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {editing && (
        <OrderForm order={editing === "new" ? null : editing} userName={userName} onClose={() => setEditing(null)} />
      )}
    </>
  );
}

function OrderForm({ order, userName, onClose }: { order: Order | null; userName: string; onClose: () => void }) {
  const qc = useQueryClient();
  const [form, setForm] = useState<Omit<Order, "id">>(order ? { ...order } : blank(userName));

  const save = useMutation({
    mutationFn: (): Promise<unknown> => (order ? orderApi.update({ ...form, id: order.id }) : orderApi.create(form)),
    onSuccess: async () => {
      await qc.invalidateQueries({ queryKey: ["orders"] });
      onClose();
    },
  });

  // Deliberately no HTML "required": the server-side validation (FluentValidation) is the source of truth
  // and its field errors are rendered by <ErrorBox>.
  const text = (key: keyof Omit<Order, "id">, label: string, props: Record<string, unknown> = {}) => (
    <Field label={label}>
      <input
        className="input"
        value={String(form[key])}
        onChange={(e) => setForm((f) => ({ ...f, [key]: e.target.value }))}
        {...props}
      />
    </Field>
  );

  return (
    <Modal title={order ? `Edit order ${order.id}` : "New order"} onClose={onClose}>
      <form
        noValidate
        className="grid gap-4 sm:grid-cols-2"
        onSubmit={(e) => {
          e.preventDefault();
          save.mutate();
        }}
      >
        {text("userName", "User name")}
        <Field label="Total price">
          <input
            className="input"
            type="number"
            step="0.01"
            value={form.totalPrice}
            onChange={(e) => setForm((f) => ({ ...f, totalPrice: Number(e.target.value) }))}
          />
        </Field>
        {text("firstName", "First name")}
        {text("lastName", "Last name")}
        <div className="sm:col-span-2">{text("emailAddress", "Email")}</div>
        <div className="sm:col-span-2">{text("addressLine", "Address")}</div>
        {text("country", "Country")}
        {text("state", "State")}
        {text("zipCode", "Zip code")}
        <Field label="Payment method">
          <select
            className="input"
            value={form.paymentMethod}
            onChange={(e) => setForm((f) => ({ ...f, paymentMethod: Number(e.target.value) }))}
          >
            {Object.entries(PAYMENT_METHODS).map(([value, label]) => (
              <option key={value} value={value}>
                {label}
              </option>
            ))}
          </select>
        </Field>
        {text("cardName", "Name on card")}
        {text("cardNumber", "Card number", { autoComplete: "off" })}
        {text("expiration", "Expiration")}
        {text("cvv", "CVV", { autoComplete: "off" })}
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
