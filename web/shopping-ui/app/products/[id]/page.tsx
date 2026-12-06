"use client";

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import Link from "next/link";
import { use, useState } from "react";
import { catalogApi, discountApi } from "@/lib/api";
import { addProductToBasket } from "@/lib/basket-actions";
import { useUserName } from "@/lib/user";
import { ErrorBox, PageHeader, Spinner, money } from "@/components/ui";

export default function ProductDetail({ params }: PageProps<"/products/[id]">) {
  const { id } = use(params);
  const qc = useQueryClient();
  const userName = useUserName();
  const [added, setAdded] = useState(false);

  const product = useQuery({ queryKey: ["product", id], queryFn: () => catalogApi.get(id) });
  const name = product.data?.name;
  // Discount.API through the gateway: the price the basket will actually charge
  const coupon = useQuery({
    queryKey: ["discount", name],
    queryFn: () => discountApi.get(name!),
    enabled: !!name,
  });

  const add = useMutation({
    mutationFn: () => addProductToBasket(userName, product.data!),
    onSuccess: () => {
      setAdded(true);
      qc.invalidateQueries({ queryKey: ["basket"] });
    },
  });

  const discount = coupon.data?.amount ?? 0;

  return (
    <>
      <PageHeader title={name ?? "Product"} subtitle="GET /Catalog/{id} and GET /Discount/{productName}" />
      <p className="mb-4 text-sm">
        <Link href="/products" className="text-indigo-600 underline">
          Back to products
        </Link>
      </p>

      {product.isPending && <Spinner />}
      <ErrorBox error={product.error ?? add.error} />

      {product.data && (
        <div className="card max-w-3xl">
          <span className="badge bg-slate-100 text-slate-600">{product.data.category}</span>
          <p className="mt-3 text-slate-700">{product.data.summary}</p>
          <p className="mt-2 whitespace-pre-line text-sm text-slate-500">{product.data.description}</p>

          <div className="mt-5 flex items-baseline gap-3">
            <span className="text-3xl font-bold">{money(Math.max(0, product.data.price - discount))}</span>
            {discount > 0 && (
              <>
                <span className="text-slate-400 line-through">{money(product.data.price)}</span>
                <span className="badge bg-emerald-100 text-emerald-700">
                  {coupon.data?.description || "Discount"}: -{money(discount)}
                </span>
              </>
            )}
          </div>

          <div className="mt-5 flex items-center gap-3">
            <button className="btn-primary" disabled={add.isPending} onClick={() => add.mutate()}>
              Add to basket
            </button>
            {added && (
              <Link href="/basket" className="text-sm font-medium text-indigo-600 underline">
                Added - go to basket
              </Link>
            )}
          </div>
        </div>
      )}
    </>
  );
}
