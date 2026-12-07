import type { Metadata } from "next";
import { Nunito } from "next/font/google";
import { Header } from "@/components/header";
import "./globals.css";

const nunito = Nunito({
  subsets: ["latin"],
  variable: "--font-nunito",
  display: "swap",
});

export const metadata: Metadata = {
  title: "Smart Storefront",
  description:
    "Thoughtful everyday finds, with recommendations picked for you.",
};

export default function RootLayout({
  children,
}: Readonly<{ children: React.ReactNode }>) {
  return (
    <html lang="en">
      <body className={nunito.variable}>
        <a className="skip-link" href="#main-content">
          Skip to content
        </a>
        <Header />
        <main id="main-content">{children}</main>
        <footer className="site-footer">
          <div className="page-width footer-inner">
            <span className="footer-brand">smartstore</span>
            <span>Useful things, thoughtfully chosen.</span>
          </div>
        </footer>
      </body>
    </html>
  );
}
