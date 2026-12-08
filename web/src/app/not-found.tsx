import Link from 'next/link';
import { RecommendationShelf } from '@/components/RecommendationShelf';

export default function NotFound() {
  return <div className="content-narrow"><p className="eyebrow">Not found</p><h1>That page wandered off.</h1><p className="intro">The address may be out of date. The collection is still here.</p><Link className="button" href="/products">Browse the shop</Link><RecommendationShelf title="A few good finds" /></div>;
}
