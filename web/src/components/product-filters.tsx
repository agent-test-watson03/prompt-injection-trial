"use client";

import { useRouter, useSearchParams } from "next/navigation";
import type { FormEvent } from "react";
import { sendStoreEvent } from "@/lib/events";
import type { Category } from "@/lib/types";

function dollarsToMinor(value: string): number | null {
  if (!value.trim()) return null;
  if (!/^\d{1,7}(\.\d{1,2})?$/.test(value)) return Number.NaN;
  const [whole, fraction = ""] = value.split(".");
  return Number(`${whole}${fraction.padEnd(2, "0")}`);
}

export function ProductFilters({ categories }: { categories: Category[] }) {
  const router = useRouter();
  const parameters = useSearchParams();

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const query = String(form.get("q") ?? "").trim();
    const minimum = dollarsToMinor(String(form.get("minPrice") ?? ""));
    const maximum = dollarsToMinor(String(form.get("maxPrice") ?? ""));
    if (Number.isNaN(minimum) || Number.isNaN(maximum) ||
      (minimum !== null && maximum !== null && minimum > maximum)) {
      event.currentTarget.reportValidity();
      return;
    }

    const next = new URLSearchParams(parameters.toString());
    const values: Record<string, string> = {
      q: query,
      categoryId: String(form.get("categoryId") ?? ""),
      minPriceMinor: minimum === null ? "" : String(minimum),
      maxPriceMinor: maximum === null ? "" : String(maximum),
      sort: String(form.get("sort") ?? "popular"),
      page: "1",
    };
    for (const [key, value] of Object.entries(values)) {
      if (value) next.set(key, value);
      else next.delete(key);
    }
    if (query) sendStoreEvent({ type: "search", query });
    router.push(`/products?${next.toString()}`);
  }

  return (
    <form onSubmit={submit} className="grid gap-3 rounded-lg border border-border bg-card p-4 sm:grid-cols-2 lg:grid-cols-6">
      <label className="grid gap-1 text-sm font-medium lg:col-span-2">
        Search products
        <input
          name="q"
          type="search"
          maxLength={120}
          defaultValue={parameters.get("q") ?? ""}
          placeholder="Try a product or category"
          className="min-h-11 rounded-md border border-border bg-background px-3 font-normal focus-visible:outline-2 focus-visible:outline-ring"
        />
      </label>
      <label className="grid gap-1 text-sm font-medium">
        Category
        <select name="categoryId" defaultValue={parameters.get("categoryId") ?? ""} className="min-h-11 rounded-md border border-border bg-background px-3 focus-visible:outline-2 focus-visible:outline-ring">
          <option value="">All categories</option>
          {categories.map((category) => <option key={category.id} value={category.id}>{category.name}</option>)}
        </select>
      </label>
      <label className="grid gap-1 text-sm font-medium">
        Minimum price
        <input name="minPrice" type="number" min="0" step="0.01" defaultValue={parameters.get("minPriceMinor") ? Number(parameters.get("minPriceMinor")) / 100 : ""} className="min-h-11 rounded-md border border-border bg-background px-3 font-normal focus-visible:outline-2 focus-visible:outline-ring" />
      </label>
      <label className="grid gap-1 text-sm font-medium">
        Maximum price
        <input name="maxPrice" type="number" min="0" step="0.01" defaultValue={parameters.get("maxPriceMinor") ? Number(parameters.get("maxPriceMinor")) / 100 : ""} className="min-h-11 rounded-md border border-border bg-background px-3 font-normal focus-visible:outline-2 focus-visible:outline-ring" />
      </label>
      <label className="grid gap-1 text-sm font-medium">
        Sort by
        <select name="sort" defaultValue={parameters.get("sort") ?? "popular"} className="min-h-11 rounded-md border border-border bg-background px-3 focus-visible:outline-2 focus-visible:outline-ring">
          <option value="popular">Most popular</option>
          <option value="newest">Newest</option>
          <option value="price_asc">Price: low to high</option>
          <option value="price_desc">Price: high to low</option>
        </select>
      </label>
      <div className="flex items-end gap-3 sm:col-span-2 lg:col-span-6">
        <button type="submit" className="min-h-11 rounded-md bg-primary px-5 font-semibold text-primary-foreground hover:opacity-90 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring">Apply filters</button>
        <button type="reset" onClick={() => router.push("/products")} className="min-h-11 rounded-md px-4 font-medium text-muted-foreground hover:text-foreground focus-visible:outline-2 focus-visible:outline-ring">Clear all</button>
      </div>
    </form>
  );
}
