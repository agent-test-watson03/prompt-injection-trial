'use client';

import Link from 'next/link';
import { useEffect, useState } from 'react';
import { request, storePath } from '@/lib/api';
import { useStore } from '@/components/StoreProvider';

type OrderLine = { productId: string; productName: string; unitPriceCents: number; quantity: number };
type Order = { id: string; status: string; totalCents: number; address: string; createdAt: string; items: OrderLine[] };

export default function OrdersPage() {
  const { user, loadingUser } = useStore();
  const [orders, setOrders] = useState<Order[]>([]);
  const [createdOrder, setCreatedOrder] = useState('');
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  useEffect(() => setCreatedOrder(new URLSearchParams(window.location.search).get('created') || ''), []);
  useEffect(() => {
    if (loadingUser) return;
    if (!user) { setLoading(false); return; }
    request<Order[]>(storePath('/orders')).then(setOrders).catch(() => setError('Your orders could not be loaded.')).finally(() => setLoading(false));
  }, [user, loadingUser]);
  if (loading || loadingUser) return <div className="content-narrow"><p className="state-message" role="status">Loading your orders…</p></div>;
  if (!user) return <div className="content-narrow"><h1>Sign in to see your orders.</h1><Link className="button" href="/login?next=%2Forders">Sign in</Link></div>;
  return <div className="content-narrow"><p className="eyebrow">Your purchases</p><h1>Orders</h1><p className="intro">A little history of the good things you’ve found.</p>{createdOrder && <p className="form-success" role="status">Order placed successfully. Your order number is {createdOrder}.</p>}{error ? <div className="state-message" role="alert">{error}<button className="text-button" onClick={() => window.location.reload()}>Try again</button></div> : orders.length === 0 ? <div className="state-message"><p>No orders yet.</p><Link className="button" href="/products">Find something good</Link></div> : orders.map(order => <article className="order-card" key={order.id}><div className="order-head"><div><p className="eyebrow">{new Date(order.createdAt).toLocaleDateString()}</p><h2>Order {order.id.slice(0, 8)}</h2></div><span>{order.status}</span><strong>{new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' }).format(order.totalCents / 100)}</strong></div><p>Delivering to {order.address}</p><ul className="order-items">{order.items.map(item => <li key={item.productId}>{item.quantity} × {item.productName} · ${(item.unitPriceCents / 100).toFixed(2)} each</li>)}</ul></article>)}</div>;
}
