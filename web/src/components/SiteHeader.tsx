'use client';

import Link from 'next/link';
import { useStore } from '@/components/StoreProvider';

export function SiteHeader() {
  const { user, cartCount } = useStore();
  return <header className="site-header">
    <div className="header-inner">
      <Link className="brand" href="/" aria-label="Smart Storefront home"><span className="brand-mark">S</span> smart<span>store</span></Link>
      <nav aria-label="Main navigation">
        <Link href="/products">Shop</Link>
        <Link href="/orders">Orders</Link>
        {user?.role === 'Admin' && <Link href="/admin">Admin</Link>}
      </nav>
      <div className="header-actions">
        {user ? <Link href="/account">{user.email.split('@')[0]}</Link> : <Link href="/login">Sign in</Link>}
        <Link className="cart-link" href="/cart" aria-label={`Cart, ${cartCount} items`}><span aria-hidden="true">Bag</span><b>{cartCount}</b></Link>
      </div>
    </div>
  </header>;
}
