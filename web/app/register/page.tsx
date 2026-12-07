import { AuthScreen } from "@/components/auth-screen";

type Search = Record<string, string | string[] | undefined>;

export default async function RegisterPage({
  searchParams,
}: {
  searchParams: Promise<Search>;
}) {
  const query = await searchParams;
  const returnTo = Array.isArray(query.returnTo)
    ? query.returnTo[0]
    : query.returnTo;
  return <AuthScreen mode="register" returnTo={returnTo} />;
}
