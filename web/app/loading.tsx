export default function Loading() {
  return (
    <div className="page-width page-top" aria-live="polite" aria-busy="true">
      <p className="loading-state">Loading your storefront…</p>
      <div className="loading-grid" aria-hidden="true">
        {Array.from({ length: 4 }, (_, index) => (
          <div className="skeleton skeleton-card" key={index} />
        ))}
      </div>
    </div>
  );
}
