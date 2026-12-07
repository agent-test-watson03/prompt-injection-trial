import { CatalogScreen } from "@/components/catalog-screen";

type Search = Record<string, string | string[] | undefined>;

function first(value: string | string[] | undefined): string {
  return Array.isArray(value) ? (value[0] ?? "") : (value ?? "");
}

export default async function ProductsPage({
  searchParams,
}: {
  searchParams: Promise<Search>;
}) {
  const query = await searchParams;
  const parsedPage = Number.parseInt(first(query.page), 10);
  return (
    <CatalogScreen
      initial={{
        q: first(query.q),
        category: first(query.category),
        minPrice: first(query.minPrice),
        maxPrice: first(query.maxPrice),
        sort: first(query.sort) || "newest",
        page: Number.isInteger(parsedPage) && parsedPage > 0 ? parsedPage : 1,
      }}
    />
  );
}
