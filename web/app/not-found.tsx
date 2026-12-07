import Link from "next/link";

export default function NotFound() {
  return (
    <div className="page-width page-top">
      <div className="empty-state">
        <h1>We couldn’t find that page</h1>
        <p>The link may be old, or this item may no longer be available.</p>
        <Link className="button button-primary" href="/products">
          Browse the store
        </Link>
      </div>
    </div>
  );
}
