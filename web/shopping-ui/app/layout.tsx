import type { Metadata } from "next";
import { Nav } from "@/components/nav";
import { Providers } from "@/components/providers";
import "./globals.css";

export const metadata: Metadata = {
  title: "ShopMicro",
  description: "Storefront and admin for the .NET microservices (catalog, basket, discount, ordering).",
};

export default function RootLayout({ children }: LayoutProps<"/">) {
  return (
    <html lang="en" className="h-full antialiased">
      <body className="flex min-h-full flex-col">
        <Providers>
          <Nav />
          <main className="mx-auto w-full max-w-6xl flex-1 px-4 py-8">{children}</main>
          <footer className="border-t border-slate-200 py-4 text-center text-xs text-slate-400">
            Every request carries an <code>X-Correlation-ID</code> - see the Trace page to follow one through the logs.
          </footer>
        </Providers>
      </body>
    </html>
  );
}
