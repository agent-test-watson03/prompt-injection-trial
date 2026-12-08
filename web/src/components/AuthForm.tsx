'use client';

import Link from 'next/link';
import { FormEvent, useState } from 'react';
import { useRouter } from 'next/navigation';
import { request, storePath, User } from '@/lib/api';
import { useStore } from '@/components/StoreProvider';

export function AuthForm({ mode }: { mode: 'login' | 'register' }) {
  const router = useRouter();
  const { signedIn } = useStore();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const registering = mode === 'register';
  async function submit(event: FormEvent) {
    event.preventDefault(); setBusy(true); setError('');
    try {
      const user = await request<User>(storePath(`/auth/${mode}`), { method: 'POST', body: JSON.stringify({ email, password }) });
      await signedIn(user);
      const destination = new URLSearchParams(window.location.search).get('next');
      router.push(destination?.startsWith('/') && !destination.startsWith('//') ? destination : '/');
    } catch (cause) {
      const message = cause instanceof Error ? cause.message : '';
      setError(message.includes('already_registered') ? 'An account already uses that email. Sign in instead.' : registering ? 'We couldn’t create your account. Check your details and try again.' : 'Email or password was not recognized.');
    } finally { setBusy(false); }
  }
  return <div className="auth-wrap"><p className="eyebrow">Smart Storefront</p><h1>{registering ? 'Create your account.' : 'Welcome back.'}</h1><p className="intro">{registering ? 'Save your bag and get better recommendations.' : 'Sign in to see your bag and orders.'}</p>{error && <p className="form-error" role="alert">{error}</p>}
    <form className="form-card" onSubmit={submit}><div className="field"><label htmlFor="email">Email address</label><input id="email" type="email" autoComplete="email" required maxLength={254} value={email} onChange={event => setEmail(event.target.value)} /></div><div className="field"><label htmlFor="password">Password</label><input id="password" type="password" autoComplete={registering ? 'new-password' : 'current-password'} required minLength={registering ? 12 : 1} maxLength={128} value={password} onChange={event => setPassword(event.target.value)} />{registering && <small>Use at least 12 characters.</small>}</div><button className="button" disabled={busy}>{busy ? 'Please wait…' : registering ? 'Create account' : 'Sign in'}</button></form>
    <p className="auth-switch">{registering ? 'Already have an account?' : 'New to smartstore?'} <Link href={registering ? '/login' : '/register'}>{registering ? 'Sign in' : 'Create an account'}</Link></p>
  </div>;
}
