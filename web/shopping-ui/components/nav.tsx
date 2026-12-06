"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { useState } from "react";
import { setUserName, useUserName } from "@/lib/user";

const LINKS = [
  { href: "/", label: "Dashboard" },
  { href: "/products", label: "Products" },
  { href: "/basket", label: "Basket" },
  { href: "/orders", label: "Orders" },
  { href: "/discounts", label: "Discounts" },
  { href: "/trace", label: "Trace" },
];

export function Nav() {
  const pathname = usePathname();
  const userName = useUserName();
  const [draft, setDraft] = useState<string | null>(null);

  return (
    <header className="sticky top-0 z-40 border-b border-slate-200 bg-white/90 backdrop-blur">
      <div className="mx-auto flex max-w-6xl flex-wrap items-center gap-x-6 gap-y-2 px-4 py-3">
        <Link href="/" className="text-lg font-bold tracking-tight text-indigo-600">
          Shop<span className="text-slate-900">Micro</span>
        </Link>
        <nav className="flex flex-1 flex-wrap gap-1">
          {LINKS.map(({ href, label }) => {
            const active = href === "/" ? pathname === "/" : pathname.startsWith(href);
            return (
              <Link
                key={href}
                href={href}
                className={`rounded-lg px-3 py-1.5 text-sm font-medium ${
                  active ? "bg-indigo-50 text-indigo-700" : "text-slate-600 hover:bg-slate-100"
                }`}
              >
                {label}
              </Link>
            );
          })}
        </nav>
        <form
          className="flex items-center gap-2"
          onSubmit={(e) => {
            e.preventDefault();
            if (draft !== null) setUserName(draft);
            setDraft(null);
          }}
        >
          <label htmlFor="user" className="text-xs font-semibold uppercase tracking-wide text-slate-500">
            User
          </label>
          <input
            id="user"
            className="input w-32 py-1"
            value={draft ?? userName}
            onChange={(e) => setDraft(e.target.value)}
            onBlur={() => {
              if (draft !== null) setUserName(draft);
              setDraft(null);
            }}
          />
        </form>
      </div>
    </header>
  );
}
