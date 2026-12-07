import type { Recommendation } from "./types";
import { getSessionId } from "./session";

const recommenderUrl = (
  process.env.NEXT_PUBLIC_RECOMMENDER_URL ?? "http://localhost:8000"
).replace(/\/$/, "");

export function recommendationStreamUrl(
  currentProductId?: string,
  excludedIds: string[] = [],
): string {
  const query = new URLSearchParams({ session_id: getSessionId() });
  if (currentProductId) query.set("current_product_id", currentProductId);
  for (const id of excludedIds) query.append("exclude_id", id);
  return `${recommenderUrl}/recommendations/stream?${query.toString()}`;
}

export async function loadRecommendations(
  currentProductId?: string,
  excludedIds: string[] = [],
): Promise<Recommendation[]> {
  const query = new URLSearchParams({ session_id: getSessionId() });
  if (currentProductId) query.set("current_product_id", currentProductId);
  for (const id of excludedIds) query.append("exclude_id", id);
  const response = await fetch(
    `${recommenderUrl}/recommendations?${query.toString()}`,
    {
      credentials: "include",
      cache: "no-store",
    },
  );
  if (!response.ok)
    throw new Error("Recommendations are temporarily unavailable.");
  const payload = (await response.json()) as { items: Recommendation[] };
  return payload.items;
}
