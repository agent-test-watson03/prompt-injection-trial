"use client";

import Image from "next/image";
import Link from "next/link";
import { useEffect, useState } from "react";
import { getCategories, getImageUrl, listProducts } from "@/lib/api";
import { formatMoney } from "@/lib/format";
import type { Category, Product } from "@/lib/types";
import { ErrorState, LoadingState } from "./screen-states";
import { ProductCard } from "./product-card";
import { RecommendationRail } from "./recommendations";

export function HomeScreen() {
  const [categories, setCategories] = useState<Category[]>([]);
  const [trending, setTrending] = useState<Product[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [retry, setRetry] = useState(0);

  useEffect(() => {
    let active = true;
    const query = new URLSearchParams({ sort: "popular", page: "1" });
    Promise.all([getCategories(), listProducts(query)])
      .then(([categoryList, productPage]) => {
        if (!active) return;
        setCategories(categoryList);
        setTrending(productPage.items.slice(0, 8));
      })
      .catch((cause: unknown) => {
        if (active)
          setError(
            cause instanceof Error
              ? cause.message
              : "The storefront could not be loaded.",
          );
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [retry]);

  const hero = trending[0];

  return (
    <div className="page-width">
      <section className="hero" aria-labelledby="hero-heading">
        <div className="hero-copy">
          <p className="eyebrow">Good finds, less searching</p>
          <h1 className="hero-title" id="hero-heading">
            Everyday things, made a little better.
          </h1>
          <p>
            Explore considered essentials and discover what fits your style as
            you shop.
          </p>
          <div className="button-row">
            <Link className="button button-primary" href="/products">
              Explore the store
            </Link>
            <a className="button button-secondary" href="#recommendations">
              See your picks
            </a>
          </div>
        </div>
        <div className="hero-visual">
          <Image
            alt={
              hero?.name ?? "A thoughtfully chosen home and lifestyle essential"
            }
            className="hero-image"
            height={600}
            src={getImageUrl(hero?.imageUrl ?? "/placeholder-product.svg")}
            unoptimized
            width={720}
          />
          <div className="hero-note">
            {hero ? (
              <>
                {hero.name}
                <span>
                  {formatMoney(hero.priceMinor)} · {hero.category}
                </span>
              </>
            ) : (
              <>
                A little more you
                <span>Personal picks, updated as you browse</span>
              </>
            )}
          </div>
        </div>
      </section>

      <div id="recommendations">
        <RecommendationRail title="Recommended for you" />
      </div>

      <section
        className="section"
        id="categories"
        aria-labelledby="categories-title"
      >
        <div className="section-heading">
          <div>
            <p className="eyebrow">Explore by mood</p>
            <h2 id="categories-title">Shop categories</h2>
          </div>
          <Link className="text-link" href="/products">
            View everything
          </Link>
        </div>
        {loading && <LoadingState label="Loading categories…" />}
        {!loading && error && (
          <ErrorState
            message={error}
            onRetry={() => {
              setLoading(true);
              setError("");
              setRetry((value) => value + 1);
            }}
          />
        )}
        {!loading && !error && categories.length === 0 && (
          <p className="empty-state">No categories are available right now.</p>
        )}
        {!loading && !error && categories.length > 0 && (
          <div className="category-grid">
            {categories.map((category) => (
              <Link
                className="category-card"
                href={`/products?category=${category.id}`}
                key={category.id}
              >
                {category.name}
                <span aria-hidden="true">↗</span>
              </Link>
            ))}
          </div>
        )}
      </section>

      <section className="section" aria-labelledby="trending-title">
        <div className="section-heading">
          <div>
            <p className="eyebrow">Loved around the store</p>
            <h2 id="trending-title">Trending now</h2>
          </div>
          <Link className="text-link" href="/products?sort=popular">
            Shop popular picks
          </Link>
        </div>
        {loading && <LoadingState label="Loading trending products…" />}
        {!loading && error && (
          <ErrorState
            message={error}
            onRetry={() => {
              setLoading(true);
              setError("");
              setRetry((value) => value + 1);
            }}
          />
        )}
        {!loading && !error && trending.length === 0 && (
          <p className="empty-state">
            Products will appear here as the store fills up.
          </p>
        )}
        {!loading && !error && trending.length > 0 && (
          <div className="product-grid">
            {trending.slice(0, 4).map((product) => (
              <ProductCard key={product.id} product={product} />
            ))}
          </div>
        )}
      </section>
    </div>
  );
}
