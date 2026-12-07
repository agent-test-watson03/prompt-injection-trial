"use client";

export default function GlobalError({
  reset,
}: {
  error: Error & { digest?: string };
  reset: () => void;
}) {
  return (
    <div className="page-width page-top">
      <div className="empty-state" role="alert">
        <h1>Something went wrong</h1>
        <p>
          The page could not be loaded. Your cart and account are still safe.
        </p>
        <button className="button button-primary" onClick={reset} type="button">
          Try again
        </button>
      </div>
    </div>
  );
}
