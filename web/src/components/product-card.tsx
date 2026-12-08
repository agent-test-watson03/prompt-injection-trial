import Image from "next/image";
import Link from "next/link";
import { formatMoney } from "@/lib/store";
import type { Product } from "@/lib/types";

export function ProductCard({ product }: { product: Product & { reason?: string } }) {
  const stockLabel = product.stock === 0
    ? "Sold out"
    : product.stock <= 5
      ? `Only ${product.stock} left`
      : "In stock";

  return (
    <li className="group min-w-0">
      <Link
        href={`/products/${product.id}`}
        className="block h-full rounded-lg bg-card p-3 shadow-sm transition-transform duration-150 hover:-translate-y-0.5 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
      >
        <div className="relative aspect-[4/3] overflow-hidden rounded-md bg-muted">
          <Image
            src={product.imageUrl}
            alt={product.name}
            fill
            sizes="(max-width: 640px) 45vw, (max-width: 1024px) 30vw, 20vw"
            className="object-cover transition-transform duration-200 group-hover:scale-[1.02]"
          />
        </div>
        <div className="flex min-h-24 flex-col gap-2 px-1 pt-3">
          <h3 className="line-clamp-1 font-heading font-medium text-foreground">{product.name}</h3>
          <p className="line-clamp-1 text-sm text-muted-foreground">{product.categoryName}</p>
          {product.reason && <span className="text-xs font-medium text-primary">{product.reason}</span>}
          <div className="mt-auto flex items-center justify-between gap-2">
            <span className="font-semibold tabular-nums">{formatMoney(product.priceMinor)}</span>
            <span className={`rounded-full px-2 py-1 text-xs ${product.stock <= 5 ? "bg-amber-100 text-amber-900" : "bg-muted text-muted-foreground"}`}>
              {stockLabel}
            </span>
          </div>
        </div>
      </Link>
    </li>
  );
}
