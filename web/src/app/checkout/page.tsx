'use client';

import Link from 'next/link';
import { FormEvent, useRef, useState } from 'react';
import { useRouter } from 'next/navigation';
import { request, storePath, money } from '@/lib/api';
import { useStore } from '@/components/StoreProvider';

export default function CheckoutPage() {
  const router = useRouter();
  const { user, cart, loadingUser, refresh } = useStore();
  const key = useRef<string | null>(null);
  const [address, setAddress] = useState('');
  const [paymentOutcome, setPaymentOutcome] = useState('success');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  async function submit(event: FormEvent) {
    event.preventDefault(); setBusy(true); setError('');
    try {
      const order = await request<{ id: string }>(storePath('/checkout'), { method: 'POST', headers: { 'Idempotency-Key': key.current ?? (key.current = crypto.randomUUID()) }, body: JSON.stringify({ address, paymentOutcome }) });
      await refresh();
      router.push(`/orders?created=${encodeURIComponent(order.id)}`);
    } catch (cause) {
      const message = cause instanceof Error ? cause.message : '';
      setError(message.includes('payment_failed') ? 'Payment was declined. Your bag and stock are unchanged; choose the success option to try again.' : message.includes('insufficient_stock') ? 'One or more items just sold out. Your bag is unchanged; return to update it.' : 'Checkout could not be completed. Your bag is unchanged. Please try again.');
    } finally { setBusy(false); }
  }
  if (loadingUser) return <div className="content-narrow"><p className="state-message">Loading checkout…</p></div>;
  if (!user) return <div className="content-narrow"><h1>Sign in to finish up.</h1><p className="intro">Your guest bag will be waiting after you sign in.</p><Link className="button" href="/login?next=%2Fcheckout">Sign in</Link></div>;
  if (!cart || cart.items.length === 0) return <div className="content-narrow"><h1>Your bag is empty.</h1><Link className="button" href="/products">Browse the shop</Link></div>;
  return <div className="content-narrow"><p className="eyebrow">Almost yours</p><h1>Checkout</h1><p className="intro">A local demo checkout — no real payment is taken.</p>
    {error && <p className="form-error" role="alert">{error}</p>}
    <div className="checkout-grid"><form className="form-card" onSubmit={submit}>
      <div className="field"><label htmlFor="address">Shipping address</label><textarea id="address" value={address} onChange={event => setAddress(event.target.value)} minLength={10} maxLength={500} required placeholder="Street, city, postal code" /></div>
      <fieldset className="field" style={{ border: 0, padding: 0, margin: 0 }}><legend className="field-label">Demo payment result</legend><div className="payment-choice"><label><input type="radio" name="payment" value="success" checked={paymentOutcome === 'success'} onChange={event => setPaymentOutcome(event.target.value)} />Success</label><label><input type="radio" name="payment" value="failure" checked={paymentOutcome === 'failure'} onChange={event => setPaymentOutcome(event.target.value)} />Failure</label></div></fieldset>
      <button className="button" disabled={busy}>{busy ? 'Placing order…' : 'Place order'}</button>
    </form><aside className="checkout-summary"><h2>Order summary</h2><ul>{cart.items.map(line => <li key={line.product.id}>{line.quantity} × {line.product.name} — {money(line.lineTotalCents)}</li>)}</ul><div className="cart-total"><span>Total</span><span>{money(cart.totalCents)}</span></div></aside></div>
  </div>;
}
