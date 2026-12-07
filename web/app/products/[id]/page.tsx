import { ProductScreen } from "@/components/product-screen";

export default async function ProductPage({
  params,
}: {
  params: Promise<{ id: string }>;
}) {
  const { id } = await params;
  return <ProductScreen id={id} />;
}
