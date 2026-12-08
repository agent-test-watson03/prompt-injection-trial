import type { Metadata } from 'next';
import { StoreProvider } from '@/components/StoreProvider';
import { SiteHeader } from '@/components/SiteHeader';
import './globals.css';

export const metadata: Metadata = {
  title: 'Smart Storefront — everyday finds, thoughtfully picked',
  description: 'Discover useful finds and recommendations that get better as you shop.',
};

export default function RootLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  return <html lang="en"><body><StoreProvider><SiteHeader /><main>{children}</main><footer className="site-footer"><div className="footer-inner"><span className="brand">smart<span>store</span></span><p>Good finds for everyday living.</p><span>Demo storefront · Secure local checkout</span></div></footer></StoreProvider></body></html>;
}
