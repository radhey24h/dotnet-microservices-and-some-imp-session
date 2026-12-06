"use client";

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { basketApi } from "@/lib/api";
import { saveItems } from "@/lib/basket-actions";
import { useUserName } from "@/lib/user";
import { PAYMENT_METHODS, type BasketCheckout, type ShoppingCart } from "@/lib/types";
import { ErrorBox, Field, Modal, PageHeader, Spinner, money } from "@/components/ui";

export default function BasketPage() {
  const qc = useQueryClient();
  const userName = useUserName();
  const [checkingOut, setCheckingOut] = useState(false);

  const basket = useQuery({ queryKey: ["basket", userName], queryFn: () => basketApi.get(userName) });
  const refresh = (cart: ShoppingCart) => qc.setQueryData(["basket", userName], cart);

  const change = useMutation({
    mutationFn: (items: ShoppingCart["items"]) => saveItems(userName, items),
    onSuccess: refresh,
  });
  const clear = useMutation({
    mutationFn: () => basketApi.remove(userName),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["basket", userName] }),
  });

  const items = basket.data?.items ?? [];

  return (
    <>
      <PageHeader
        title="Basket"
        subtitle={`Basket.API for "${userName}". Prices already include the Discount.Grpc coupon.`}
        actions={
          items.length > 0 && (
            <button className="btn-danger" disabled={clear.isPending} onClick={() => clear.mutate()}>
              Clear basket
            </button>
          )
        }
      />

      <div className="mb-4">
        <ErrorBox error={basket.error ?? change.error ?? clear.error} />
      </div>
      {basket.isPending && <Spinner />}

      {basket.data && items.length === 0 && (
        <p className="py-8 text-center text-slate-500">
          The basket is empty.{" "}
          <Link href="/products" className="text-indigo-600 underline">
            Browse products
          </Link>
        </p>
      )}

      {items.length > 0 && (
        <div className="card overflow-x-auto">
          <table className="w-full text-sm">
            <thead>
              <tr className="text-left text-xs uppercase text-slate-500">
                <th className="pb-2">Product</th>
                <th className="pb-2">Color</th>
                <th className="pb-2 text-right">Unit price</th>
                <th className="pb-2 text-center">Qty</th>
                <th className="pb-2 text-right">Subtotal</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {items.map((item) => (
                <tr key={item.productId} className="border-t border-slate-100">
                  <td className="py-3 font-medium">
                    <Link href={`/products/${item.productId}`} className="hover:text-indigo-600">
                      {item.productName}
                    </Link>
                  </td>
                  <td className="py-3">{item.color}</td>
                  <td className="py-3 text-right">{money(item.price)}</td>
                  <td className="py-3">
                    <div className="flex items-center justify-center gap-2">
                      <button
                        className="btn-secondary px-2.5 py-1"
                        disabled={change.isPending}
                        onClick={() =>
                          change.mutate(
                            item.quantity <= 1
                              ? items.filter((i) => i !== item)
                              : items.map((i) => (i === item ? { ...i, quantity: i.quantity - 1 } : i)),
                          )
                        }
                      >
                        −
                      </button>
                      <span className="w-6 text-center">{item.quantity}</span>
                      <button
                        className="btn-secondary px-2.5 py-1"
                        disabled={change.isPending}
                        onClick={() => change.mutate(items.map((i) => (i === item ? { ...i, quantity: i.quantity + 1 } : i)))}
                      >
                        +
                      </button>
                    </div>
                  </td>
                  <td className="py-3 text-right">{money(item.price * item.quantity)}</td>
                  <td className="py-3 text-right">
                    <button
                      className="btn-danger px-2.5 py-1"
                      disabled={change.isPending}
                      onClick={() => change.mutate(items.filter((i) => i !== item))}
                    >
                      Remove
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          <div className="mt-4 flex items-center justify-between border-t border-slate-200 pt-4">
            <span className="text-lg font-bold">Total {money(basket.data?.totalPrice ?? 0)}</span>
            <button className="btn-primary" onClick={() => setCheckingOut(true)}>
              Checkout
            </button>
          </div>
        </div>
      )}

      {checkingOut && basket.data && (
        <CheckoutForm userName={userName} total={basket.data.totalPrice} onClose={() => setCheckingOut(false)} />
      )}
    </>
  );
}

function CheckoutForm({ userName, total, onClose }: { userName: string; total: number; onClose: () => void }) {
  const qc = useQueryClient();
  const router = useRouter();
  const [form, setForm] = useState<BasketCheckout>({
    userName,
    totalPrice: total,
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
  const text = (key: keyof BasketCheckout, label: string, props: Record<string, unknown> = {}) => (
    <Field label={label}>
      <input
        className="input"
        required
        value={String(form[key])}
        onChange={(e) => setForm((f) => ({ ...f, [key]: e.target.value }))}
        {...props}
      />
    </Field>
  );

  // POST /Basket/Checkout answers 202: the order is created asynchronously by Ordering.API via RabbitMQ
  const checkout = useMutation({
    mutationFn: () => basketApi.checkout(form),
    onSuccess: async () => {
      await qc.invalidateQueries({ queryKey: ["basket"] });
      router.push("/orders?placed=1");
    },
  });

  return (
    <Modal title="Checkout" onClose={onClose}>
      <form
        className="grid gap-4 sm:grid-cols-2"
        onSubmit={(e) => {
          e.preventDefault();
          checkout.mutate();
        }}
      >
        {text("firstName", "First name")}
        {text("lastName", "Last name")}
        <div className="sm:col-span-2">{text("emailAddress", "Email", { type: "email" })}</div>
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
        {text("cardNumber", "Card number", { inputMode: "numeric", autoComplete: "off" })}
        {text("expiration", "Expiration", { placeholder: "MM/YY" })}
        {text("cvv", "CVV", { inputMode: "numeric", autoComplete: "off", maxLength: 4 })}
        <div className="sm:col-span-2">
          <ErrorBox error={checkout.error} />
        </div>
        <div className="flex items-center justify-between sm:col-span-2">
          <span className="font-semibold">Total {money(total)}</span>
          <div className="flex gap-2">
            <button type="button" className="btn-secondary" onClick={onClose}>
              Cancel
            </button>
            <button className="btn-primary" disabled={checkout.isPending}>
              {checkout.isPending ? "Placing order..." : "Place order"}
            </button>
          </div>
        </div>
      </form>
    </Modal>
  );
}
