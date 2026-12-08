import Image from "next/image";
import Link from "next/link";
import { ProductGrid } from "@/components/product-grid";
import { RecommendationStrip } from "@/components/recommendation-strip";
import { getCategories, getProducts } from "@/lib/store";

export const dynamic = "force-dynamic";

export default async function HomePage() {
  const popularParams = new URLSearchParams({ sort: "popular", page: "1", limit: "8" });
  const [categories, popular] = await Promise.all([
    getCategories(),
    getProducts(popularParams),
  ]);
  const featured = popular.items[0];

  return (
    <main className="mx-auto w-full max-w-7xl space-y-16 px-4 py-8 sm:px-6 sm:py-12">
      <section className="relative isolate overflow-hidden rounded-xl bg-primary px-6 py-10 text-primary-foreground sm:px-10 sm:py-14 lg:min-h-[25rem] lg:px-14">
        {featured && (
          <Image
            src={featured.imageUrl}
            alt=""
            fill
            priority
            sizes="(max-width: 1024px) 100vw, 50vw"
            className="-z-10 object-cover opacity-20"
          />
        )}
        <div className="absolute inset-0 -z-10 bg-linear-to-r from-primary via-primary/90 to-primary/30" />
        <div className="relative max-w-2xl space-y-6">
          <p className="text-sm font-semibold uppercase tracking-widest">A better kind of everyday</p>
          <h1 className="font-heading text-4xl font-semibold tracking-tight sm:text-5xl lg:text-6xl">
            Find things you’ll love to keep.
          </h1>
          <p className="max-w-xl text-lg leading-7 text-primary-foreground/90">
            Discover thoughtful essentials, fresh ideas, and recommendations shaped by what you enjoy.
          </p>
          <div className="flex flex-wrap gap-3">
            <Link href="/products" className="inline-flex min-h-12 items-center rounded-md bg-card px-5 font-semibold text-foreground hover:opacity-90 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring">
              Explore the collection
            </Link>
            {featured && (
              <Link href={`/products/${featured.id}`} className="inline-flex min-h-12 items-center rounded-md border border-primary-foreground/70 px-5 font-semibold hover:bg-primary-foreground/10 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring">
                Shop {featured.categoryName}
              </Link>
            )}
          </div>
        </div>
      </section>

      <section aria-labelledby="categories-title" className="space-y-5">
        <div className="flex flex-wrap items-end justify-between gap-3">
          <div>
            <p className="text-sm font-semibold uppercase tracking-widest text-primary">Browse by interest</p>
            <h2 id="categories-title" className="font-heading text-2xl font-semibold sm:text-3xl">Explore categories</h2>
          </div>
          <Link href="/products" className="font-medium text-primary underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-ring">View every product</Link>
        </div>
        {categories.length === 0 ? (
          <p className="rounded-lg border border-dashed border-border p-8 text-center text-muted-foreground">Categories will appear here soon.</p>
        ) : (
          <ul className="grid grid-cols-2 gap-3 sm:grid-cols-4">
            {categories.map((category, index) => (
              <li key={category.id}>
                <Link href={`/products?categoryId=${category.id}`} className="flex min-h-24 items-end rounded-lg border border-border bg-card p-4 font-heading text-lg font-medium transition-colors hover:border-primary hover:bg-muted focus-visible:outline-2 focus-visible:outline-ring sm:min-h-32 sm:p-5">
                  <span className="mr-3 text-sm font-normal text-primary">{String(index + 1).padStart(2, "0")}</span>
                  {category.name}
                </Link>
              </li>
            ))}
          </ul>
        )}
      </section>

      <RecommendationStrip title="Recommended for you" />

      <section aria-labelledby="trending-title" className="space-y-5">
        <div className="flex flex-wrap items-end justify-between gap-3">
          <div>
            <p className="text-sm font-semibold uppercase tracking-widest text-primary">Loved by shoppers</p>
            <h2 id="trending-title" className="font-heading text-2xl font-semibold sm:text-3xl">Trending now</h2>
          </div>
          <Link href="/products?sort=popular" className="font-medium text-primary underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-ring">Browse popular finds</Link>
        </div>
        {popular.items.length === 0 ? (
          <p className="rounded-lg border border-dashed border-border p-8 text-center text-muted-foreground">New products are on their way.</p>
        ) : (
          <ProductGrid products={popular.items} />
        )}
      </section>
    </main>
  );
}
