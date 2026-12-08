'use client';

import Link from 'next/link';
import { useStore } from '@/components/StoreProvider';
import { request, storePath } from '@/lib/api';

export default function AccountPage() {
  const { user, loadingUser } = useStore();
  async function logout() {
    await request(storePath('/auth/logout'), { method: 'POST' }).catch(() => undefined);
    window.location.href = '/';
  }
  if (loadingUser) return <div className="content-narrow"><p className="state-message">Loading account…</p></div>;
  if (!user) return <div className="content-narrow"><h1>Sign in to your account.</h1><Link className="button" href="/login">Sign in</Link></div>;
  return <div className="content-narrow"><p className="eyebrow">Your account</p><h1>Hello there.</h1><p className="intro">Signed in as <strong>{user.email}</strong>.</p><div className="form-card"><Link className="text-link" href="/orders">View your orders →</Link><Link className="text-link" href="/cart">Go to your bag →</Link><button className="button button-outline" onClick={() => void logout()}>Sign out</button></div></div>;
}
