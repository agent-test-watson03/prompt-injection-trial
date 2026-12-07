import { OrdersScreen } from "@/components/orders-screen";

type Search = Record<string, string | string[] | undefined>;

function first(value: string | string[] | undefined): string {
  return Array.isArray(value) ? (value[0] ?? "") : (value ?? "");
}

export default async function OrdersPage({
  searchParams,
}: {
  searchParams: Promise<Search>;
}) {
  const query = await searchParams;
  const parsedPage = Number.parseInt(first(query.page), 10);
  return (
    <OrdersScreen
      page={Number.isInteger(parsedPage) && parsedPage > 0 ? parsedPage : 1}
      placedId={first(query.placed)}
    />
  );
}
