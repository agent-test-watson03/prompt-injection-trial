import Link from "next/link";

export function ProductPagination({
  currentPage,
  total,
  limit,
  query,
}: {
  currentPage: number;
  total: number;
  limit: number;
  query: string;
}) {
  const pageCount = Math.max(1, Math.ceil(total / limit));
  if (pageCount <= 1) return null;
  const parameters = new URLSearchParams(query);
  const linkFor = (page: number) => {
    parameters.set("page", String(page));
    return `/products?${parameters.toString()}`;
  };

  return (
    <nav aria-label="Product pages" className="flex items-center justify-between gap-4">
      <span className="text-sm text-muted-foreground">Page {currentPage} of {pageCount}</span>
      <div className="flex gap-2">
        {currentPage > 1 && <Link href={linkFor(currentPage - 1)} className="min-h-11 rounded-md border border-border bg-card px-4 py-2 hover:border-primary focus-visible:outline-2 focus-visible:outline-ring">Previous</Link>}
        {currentPage < pageCount && <Link href={linkFor(currentPage + 1)} className="min-h-11 rounded-md border border-border bg-card px-4 py-2 hover:border-primary focus-visible:outline-2 focus-visible:outline-ring">Next</Link>}
      </div>
    </nav>
  );
}
